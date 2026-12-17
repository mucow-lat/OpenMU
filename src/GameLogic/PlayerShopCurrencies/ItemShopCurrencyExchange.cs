// <copyright file="ItemShopCurrencyExchange.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerShopCurrencies;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Views.Inventory;

/// <summary>
/// Pays prices in items, e.g. jewels, by moving them from the inventory of the buyer to the one of the seller.
/// </summary>
/// <remarks>
/// A single item counts one piece, bundles of the jewel mix count their pieces. Items are moved as they are;
/// only when a bundle has more pieces than needed, the paid ones are split off into a new item for the seller,
/// and the rest stays with the buyer. Single items never arrive as a bundle: bundling costs a fee at the NPC,
/// which a purchase between two own characters would avoid. Taking items out of a bundle is free anyway.
/// Everything happens within the persistence context of the <see cref="ShopPurchase.TradeContext"/>, which also
/// moves the sold item, so that everything is saved together.
/// </remarks>
public sealed class ItemShopCurrencyExchange : IShopCurrencyExchange
{
    /// <summary>
    /// The number of pieces of a bundle per bundle level, which matches the jewel mix (<c>ItemStackAction</c>).
    /// </summary>
    private const int PiecesPerBundleLevel = 10;

    /// <summary>
    /// The highest level of a bundle which the jewel mix creates: bundles of 10, 20 or 30 pieces have the levels 0 to 2.
    /// </summary>
    /// <remarks>
    /// Bundles with a higher level can't be created by players, and unstacking them doesn't give their pieces back,
    /// so they're not accepted as payment.
    /// </remarks>
    private const byte MaximumBundleLevel = 2;

    /// <inheritdoc />
    public ShopPaymentResult CheckFunds(Player buyer, ShopPrice price)
    {
        var rows = GetPaymentRows(buyer, price.PriceItem);
        return rows.Sum(r => r.Pieces) < price.Amount ? ShopPaymentResult.LackOfCurrency : ShopPaymentResult.Success;
    }

    /// <inheritdoc />
    public async ValueTask<ShopPaymentResult> TryPayAsync(ShopPurchase purchase)
    {
        var rows = GetPaymentRows(purchase.Buyer, purchase.Price.PriceItem);
        if (rows.Sum(r => r.Pieces) < purchase.Price.Amount)
        {
            return ShopPaymentResult.LackOfCurrency;
        }

        var selectedRows = SelectRows(rows, purchase.Price.Amount);
        if (purchase.Buyer.Inventory is not { } buyerInventory || purchase.Seller.Inventory is not { } sellerInventory)
        {
            return ShopPaymentResult.Failed;
        }

        // The price items and bundles take one slot each.
        var sellerSlots = sellerInventory.FreeSlots.Take(selectedRows.Count).ToList();
        if (sellerSlots.Count < selectedRows.Count)
        {
            return ShopPaymentResult.SellerInventoryFull;
        }

        for (var i = 0; i < selectedRows.Count; i++)
        {
            var (item, pieces, paidPieces) = selectedRows[i];
            if (paidPieces < pieces)
            {
                if (!await TrySplitBundleAsync(purchase, item, pieces, paidPieces, sellerSlots[i]).ConfigureAwait(false))
                {
                    await this.UndoAsync(purchase).ConfigureAwait(false);
                    return ShopPaymentResult.Failed;
                }

                continue;
            }

            var buyerSlot = item.ItemSlot;
            purchase.TradeContext.Attach(item);
            await buyerInventory.RemoveItemAsync(item).ConfigureAwait(false);
            item.ItemSlot = sellerSlots[i];
            if (!await sellerInventory.AddItemAsync(sellerSlots[i], item).ConfigureAwait(false))
            {
                // Shouldn't happen, because the slot was free. Undo everything.
                item.ItemSlot = buyerSlot;
                await buyerInventory.AddItemAsync(buyerSlot, item).ConfigureAwait(false);
                await this.UndoAsync(purchase).ConfigureAwait(false);
                purchase.TradeContext.Detach(item);
                purchase.Buyer.Logger.LogError("Couldn't move {item} to the free slot {slot} of the inventory of {seller}.", item, sellerSlots[i], purchase.Seller);
                return ShopPaymentResult.Failed;
            }

            purchase.PaymentItems.Add((item, buyerSlot));
        }

        return ShopPaymentResult.Success;
    }

    /// <inheritdoc />
    public async ValueTask UndoAsync(ShopPurchase purchase)
    {
        foreach (var (item, buyerSlot) in purchase.PaymentItems)
        {
            await purchase.Seller.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            item.ItemSlot = buyerSlot;
            await purchase.Buyer.Inventory!.AddItemAsync(buyerSlot, item).ConfigureAwait(false);
            purchase.TradeContext.Detach(item);
        }

        purchase.PaymentItems.Clear();

        foreach (var split in purchase.BundleSplits)
        {
            await purchase.Seller.Inventory!.RemoveItemAsync(split.PaidPart).ConfigureAwait(false);
            purchase.TradeContext.Detach(split.PaidPart);
            split.Bundle.Definition = split.OriginalDefinition;
            split.Bundle.Level = split.OriginalLevel;
            split.Bundle.Durability = split.OriginalDurability;
            purchase.TradeContext.Detach(split.Bundle);
        }

        purchase.BundleSplits.Clear();
    }

    /// <inheritdoc />
    public async ValueTask NotifySellerAsync(ShopPurchase purchase)
    {
        foreach (var (item, _) in purchase.PaymentItems)
        {
            await purchase.Seller.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        }

        foreach (var split in purchase.BundleSplits)
        {
            await purchase.Seller.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(split.PaidPart)).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NotifyBuyerAsync(ShopPurchase purchase)
    {
        foreach (var (_, buyerSlot) in purchase.PaymentItems)
        {
            await purchase.Buyer.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(buyerSlot)).ConfigureAwait(false);
        }

        foreach (var split in purchase.BundleSplits)
        {
            if (split.Bundle.Definition == split.OriginalDefinition)
            {
                await purchase.Buyer.InvokeViewPlugInAsync<IItemUpgradedPlugIn>(p => p.ItemUpgradedAsync(split.Bundle)).ConfigureAwait(false);
                continue;
            }

            // It's another item for the client now.
            await purchase.Buyer.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(split.Bundle.ItemSlot)).ConfigureAwait(false);
            await purchase.Buyer.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(split.Bundle)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Selects the inventory rows which pay the price, as few as possible, because each of them needs a slot of the seller.
    /// </summary>
    /// <param name="rows">The available rows, which have to sum up to at least the price.</param>
    /// <param name="price">The price.</param>
    /// <returns>The selected rows with their paid pieces. Only the last one may be paid partially.</returns>
    internal static IReadOnlyList<(Item Item, int Pieces, int PaidPieces)> SelectRows(IReadOnlyList<(Item Item, int Pieces)> rows, int price)
    {
        var available = rows.OrderByDescending(r => r.Pieces).ToList();
        var result = new List<(Item Item, int Pieces, int PaidPieces)>();
        var remaining = price;
        while (remaining > 0)
        {
            // The smallest row which covers the rest; otherwise the biggest one.
            var index = Math.Max(0, available.FindLastIndex(r => r.Pieces >= remaining));
            var (item, pieces) = available[index];
            available.RemoveAt(index);
            var paidPieces = Math.Min(pieces, remaining);
            result.Add((item, pieces, paidPieces));
            remaining -= paidPieces;
        }

        return result;
    }

    /// <summary>
    /// Gets the items of the inventory of the buyer with which the price can be paid.
    /// </summary>
    /// <param name="buyer">The buyer.</param>
    /// <param name="priceItem">The definition of the items with which the price is paid.</param>
    /// <returns>The items with their number of pieces.</returns>
    internal static IReadOnlyList<(Item Item, int Pieces)> GetPaymentRows(Player buyer, ItemDefinition? priceItem)
    {
        if (priceItem is null || buyer.Inventory is not { } inventory)
        {
            return [];
        }

        var bundleDefinitions = buyer.GameContext.Configuration.JewelMixes
            .Where(mix => ShopPrice.IsSameItem(mix.SingleJewel, priceItem))
            .Select(mix => mix.MixedJewel)
            .OfType<ItemDefinition>()
            .ToList();

        var rows = new List<(Item Item, int Pieces)>();
        foreach (var item in inventory.Items)
        {
            if (item.ItemSlot < InventoryConstants.EquippableSlotsCount
                || item.Definition is not { IsTradable: true } definition
                || item.ItemOptions.Any()
                || item.ItemSetGroups.Any())
            {
                continue;
            }

            if (ShopPrice.IsSameItem(definition, priceItem) && item.Level == 0)
            {
                rows.Add((item, 1));
            }
            else if (item.Level <= MaximumBundleLevel && bundleDefinitions.Any(bundle => ShopPrice.IsSameItem(bundle, definition)))
            {
                rows.Add((item, GetBundlePieces(item)));
            }
            else
            {
                // not an item of the price
            }
        }

        return rows;
    }

    /// <summary>
    /// Gets the number of pieces of a bundle.
    /// </summary>
    /// <param name="bundle">The bundle.</param>
    /// <returns>
    /// The durability of a bundle of level 0 with a durability above 1, which is a bundle of any size;
    /// otherwise <see cref="PiecesPerBundleLevel"/> per level, as the jewel mix creates them.
    /// </returns>
    internal static int GetBundlePieces(Item bundle) =>
        bundle.Level == 0 && bundle.Durability > 1 ? (int)bundle.Durability : (bundle.Level + 1) * PiecesPerBundleLevel;

    /// <summary>
    /// Splits the paid pieces off a bundle of the buyer into a new item in the inventory of the seller.
    /// </summary>
    private static async ValueTask<bool> TrySplitBundleAsync(ShopPurchase purchase, Item bundle, int pieces, int paidPieces, byte sellerSlot)
    {
        var bundleDefinition = bundle.Definition!;
        var singleDefinition = purchase.Price.PriceItem!;
        var paidPart = purchase.TradeContext.CreateNew<Item>();
        SetPieces(paidPart, paidPieces);
        paidPart.ItemSlot = sellerSlot;
        if (!await purchase.Seller.Inventory!.AddItemAsync(sellerSlot, paidPart).ConfigureAwait(false))
        {
            // Shouldn't happen, because the slot was free.
            purchase.TradeContext.Detach(paidPart);
            purchase.Buyer.Logger.LogError("Couldn't add {item} to the free slot {slot} of the inventory of {seller}.", paidPart, sellerSlot, purchase.Seller);
            return false;
        }

        // Attached before it's changed, so that the context notices the change.
        purchase.TradeContext.Attach(bundle);
        purchase.BundleSplits.Add(new ShopBundleSplit(bundle, paidPart, bundleDefinition, bundle.Level, bundle.Durability));
        SetPieces(bundle, pieces - paidPieces);
        return true;

        void SetPieces(Item item, int count)
        {
            // There are no bundles of one piece.
            item.Definition = count == 1 ? singleDefinition : bundleDefinition;
            item.Level = 0;
            item.Durability = count;
        }
    }
}
