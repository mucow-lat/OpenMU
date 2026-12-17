// <copyright file="BuyRequestAction.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerActions.PlayerStore;

using MUnique.OpenMU.GameLogic.PlayerShopCurrencies;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.Interfaces;

/// <summary>
/// Action to buy an item from another player shop.
/// </summary>
public class BuyRequestAction
{
    private readonly CloseStoreAction _closeStoreAction = new();

    /// <summary>
    /// Buys the item from another player shop.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="requestedPlayer">The requested player.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="expectedItem">The item which the buyer was shown in the slot; <c>null</c>, if it doesn't matter.</param>
    /// <returns>
    /// The result of the payment; <see cref="ShopPaymentResult.Failed"/> as well, if the purchase failed for any other reason.
    /// </returns>
    public async ValueTask<ShopPaymentResult> BuyItemAsync(Player player, Player requestedPlayer, byte slot, Item? expectedItem = null)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (requestedPlayer.IsTemplatePlayer || player.IsTemplatePlayer)
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        if (!(requestedPlayer.ShopStorage?.StoreOpen ?? false))
        {
            player.Logger.LogDebug("Store not open, Character {0}", requestedPlayer.SelectedCharacter?.Name);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ShopNotOpened, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        if (slot < InventoryConstants.FirstStoreItemSlotIndex)
        {
            player.Logger.LogWarning("Store Slot too low: {0}, possible hacker", slot);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.InvalidShopSlot, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        var item = requestedPlayer.ShopStorage.GetItem(slot);
        if (item?.GetStorePrice() is not { } price)
        {
            player.Logger.LogDebug("Item unavailable, Slot {0}", slot);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        // Checked here, and not only when the item is moved into the store: the store may
        // contain it since before the item rules existed.
        if (item.Definition is { IsPersonalStoreSellable: false })
        {
            player.Logger.LogWarning(
                "Player {0} tried to buy {1} from the store of {2}, which its item definition doesn't allow to sell in a personal store.",
                player,
                item,
                requestedPlayer);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeSoldInPersonalStore)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        if (price.Kind != ShopPriceKind.Zen && !player.SupportsShopCurrencies())
        {
            // The client can't show such items, so it should never request them.
            player.Logger.LogWarning("Player {0} tried to buy {1} with a price in {2} from the store of {3}, which its client can't show.", player, item, price.Kind, requestedPlayer);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        if (!ShopPrices.IsAllowed(player.GameContext, price))
        {
            player.Logger.LogDebug("The price of item {0} isn't allowed.", item);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerShopCurrencyNotAllowed), player.GetCurrencyName(price)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        var exchange = ShopPrices.GetExchange(price);
        var fundsResult = exchange.CheckFunds(player, price);
        if (fundsResult != ShopPaymentResult.Success)
        {
            var lackingPart = price.Parts.First(part => ShopPrices.GetExchange(part.Kind).CheckFunds(player, part) != ShopPaymentResult.Success);
            await this.ShowPaymentFailedAsync(player, requestedPlayer, lackingPart, fundsResult).ConfigureAwait(false);
            return fundsResult;
        }

        // Check Inv Space
        var freeslot = player.Inventory?.CheckInvSpace(item);
        if (freeslot is null)
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
        }

        using (await requestedPlayer.ShopStorage.StoreLock.LockAsync().ConfigureAwait(false))
        {
            if (!requestedPlayer.ShopStorage.StoreOpen)
            {
                player.Logger.LogDebug("Store not open anymore, Character {0}", requestedPlayer.SelectedCharacter?.Name);
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ShopNotOpened, null)).ConfigureAwait(false);
                return ShopPaymentResult.Failed;
            }

            item = requestedPlayer.ShopStorage.GetItem(slot);
            if (item is null || (expectedItem is not null && item != expectedItem))
            {
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.InvalidShopSlot, null)).ConfigureAwait(false);
                return ShopPaymentResult.Failed;
            }

            if (item.GetStorePrice() is not { } currentPrice || !currentPrice.IsSamePrice(price))
            {
                // The seller can't change prices while the store is open, but the slot may contain another item by now.
                player.Logger.LogDebug("The price of the item changed, Slot {0}", slot);
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
                return ShopPaymentResult.Failed;
            }

            // The trade context takes every item it moves for one which the database knows already. An item
            // created since the last periodic save - a jewel taken out of a bundle, a new bundle - isn't there yet,
            // and the purchase couldn't be saved. So both save first, and nothing is moved if that fails.
            if (!await TrySaveBeforePurchaseAsync(player).ConfigureAwait(false) || !await TrySaveBeforePurchaseAsync(requestedPlayer).ConfigureAwait(false))
            {
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                return ShopPaymentResult.Failed;
            }

            player.Logger.LogDebug("BuyRequest, Item Price: {0} {1}", price.Amount, price.PriceItem?.ToString() ?? price.CoinType?.ToString() ?? "zen");
            using var itemContext = requestedPlayer.GameContext.PersistenceContextProvider.CreateNewTradeContext();
            var purchase = new ShopPurchase(player, requestedPlayer, price, itemContext);
            var paymentResult = await exchange.TryPayAsync(purchase).ConfigureAwait(false);
            if (paymentResult != ShopPaymentResult.Success)
            {
                await this.ShowPaymentFailedAsync(player, requestedPlayer, purchase.FailedPart ?? price, paymentResult).ConfigureAwait(false);
                return paymentResult;
            }

            if (!await this.TryMoveAndSaveAsync(purchase, exchange, item, slot).ConfigureAwait(false))
            {
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                return ShopPaymentResult.Failed;
            }

            await exchange.NotifySellerAsync(purchase).ConfigureAwait(false);
            await requestedPlayer.InvokeViewPlugInAsync<IItemSoldByPlayerShopPlugIn>(p => p.ItemSoldByPlayerShopAsync(slot, player)).ConfigureAwait(false);
            await requestedPlayer.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);

            // The payment leaves first: the bought item may be in a slot which it freed, and the client would remove the item instead.
            await exchange.NotifyBuyerAsync(purchase).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Success, item)).ConfigureAwait(false);

            player.GameContext.PlugInManager.GetPlugInPoint<IItemSoldToOtherPlayerPlugIn>()?.ItemSold(requestedPlayer, item, player);
        }

        if (requestedPlayer.ShopStorage.Items.Any(i => i.IsOfferedInStore()))
        {
            // this update may be sent to other players as well which are currently looking at the store
            await player.InvokeViewPlugInAsync<Views.PlayerShop.IShowShopItemListPlugIn>(p => p.ShowShopItemListAsync(requestedPlayer, true)).ConfigureAwait(false);
        }
        else
        {
            await this._closeStoreAction.CloseStoreAsync(requestedPlayer).ConfigureAwait(false);
        }

        return ShopPaymentResult.Success;
    }

    private static async ValueTask<bool> TrySaveBeforePurchaseAsync(Player player)
    {
        try
        {
            if (await player.SaveProgressAsync().ConfigureAwait(false))
            {
                return true;
            }

            player.Logger.LogError("Couldn't save {player} before a purchase in a player store; nothing is sold.", player);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Couldn't save {player} before a purchase in a player store; nothing is sold.", player);
        }

        return false;
    }

    /// <summary>
    /// Moves the paid item to the buyer and saves it together with the items it was paid with.
    /// If that fails, the item and the payment are given back.
    /// </summary>
    private async ValueTask<bool> TryMoveAndSaveAsync(ShopPurchase purchase, IShopCurrencyExchange exchange, Item item, byte slot)
    {
        var (buyer, seller, price, tradeContext) = purchase;
        var detached = false;
        tradeContext.Attach(item);
        await seller.ShopStorage!.RemoveItemAsync(item).ConfigureAwait(false);
        item.SetStorePrice(null);
        var added = false;
        try
        {
            // Checked again, because the inventory may have changed since the first check.
            if (buyer.Inventory!.CheckInvSpace(item) is { } freeSlot)
            {
                item.ItemSlot = freeSlot;
                added = await buyer.Inventory.AddItemAsync(freeSlot, item).ConfigureAwait(false);
            }

            if (added)
            {
                detached = true;
                seller.PersistenceContext.Detach(item);
                foreach (var (paymentItem, _) in purchase.PaymentItems)
                {
                    buyer.PersistenceContext.Detach(paymentItem);
                }

                foreach (var split in purchase.BundleSplits)
                {
                    buyer.PersistenceContext.Detach(split.Bundle);
                }

                if (await tradeContext.SaveChangesAsync().ConfigureAwait(false))
                {
                    buyer.PersistenceContext.Attach(item);
                    foreach (var (paymentItem, _) in purchase.PaymentItems)
                    {
                        seller.PersistenceContext.Attach(paymentItem);
                    }

                    foreach (var split in purchase.BundleSplits)
                    {
                        buyer.PersistenceContext.Attach(split.Bundle);
                        seller.PersistenceContext.Attach(split.PaidPart);
                    }

                    return true;
                }
            }

            buyer.Logger.LogError("Couldn't move {item} from the store of {seller} to {buyer}; the purchase is undone.", item, seller, buyer);
        }
        catch (Exception ex)
        {
            buyer.Logger.LogError(ex, "Couldn't save the purchase of {item} from the store of {seller} by {buyer}; it is undone.", item, seller, buyer);
        }

        // Attached before they're moved back, so that the contexts notice the moves and save them again.
        tradeContext.Detach(item);
        if (detached)
        {
            seller.PersistenceContext.Attach(item);
            foreach (var (paymentItem, _) in purchase.PaymentItems)
            {
                tradeContext.Detach(paymentItem);
                buyer.PersistenceContext.Attach(paymentItem);
            }

            foreach (var split in purchase.BundleSplits)
            {
                tradeContext.Detach(split.Bundle);
                buyer.PersistenceContext.Attach(split.Bundle);
            }
        }

        if (added)
        {
            await buyer.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        }

        item.ItemSlot = slot;
        item.SetStorePrice(price);

        // An open store doesn't accept items. Nobody else gets in between, because the caller holds the store lock.
        seller.ShopStorage.StoreOpen = false;
        var returned = await seller.ShopStorage.AddItemAsync(slot, item).ConfigureAwait(false);
        seller.ShopStorage.StoreOpen = true;
        if (!returned)
        {
            buyer.Logger.LogError("Couldn't put {item} back into slot {slot} of the store of {seller}.", item, slot, seller);
        }

        await exchange.UndoAsync(purchase).ConfigureAwait(false);
        return false;
    }

    private async ValueTask ShowPaymentFailedAsync(Player player, Player seller, ShopPrice price, ShopPaymentResult paymentResult)
    {
        var isZen = price.Kind == ShopPriceKind.Zen;
        switch (paymentResult)
        {
            case ShopPaymentResult.LackOfCurrency when isZen:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.LackOfMoney, null)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.LackOfCurrency:
                // The client shows a message about zen for the result, so we tell the actual price.
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.LackOfPriceCurrency, null)).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerShopNotEnoughCurrency), price.Amount, player.GetCurrencyName(price)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.SellerOverflow:
            case ShopPaymentResult.SellerInventoryFull:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SellerInventoryFull)).ConfigureAwait(false);
                break;
            default:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                break;
        }
    }
}