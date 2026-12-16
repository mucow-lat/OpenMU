// <copyright file="CombinedShopCurrencyExchange.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerShopCurrencies;

/// <summary>
/// Pays prices with several parts, see <see cref="ShopPrice.IsCombined"/>: everything is paid, or nothing.
/// </summary>
/// <remarks>
/// The items are paid first and the zen last, so only items have to be given back when a part can't be paid.
/// The purchases of the parts share their <see cref="ShopPurchase.PaymentItems"/>, so the items of all parts
/// are given back and notified at once.
/// </remarks>
public sealed class CombinedShopCurrencyExchange : IShopCurrencyExchange
{
    private static IShopCurrencyExchange Items => ShopPrices.GetExchange(ShopPriceKind.Item);

    private static IShopCurrencyExchange Zen => ShopPrices.GetExchange(ShopPriceKind.Zen);

    /// <inheritdoc />
    public ShopPaymentResult CheckFunds(Player buyer, ShopPrice price)
    {
        return price.Parts
            .Select(part => ShopPrices.GetExchange(part.Kind).CheckFunds(buyer, part))
            .FirstOrDefault(result => result != ShopPaymentResult.Success, ShopPaymentResult.Success);
    }

    /// <inheritdoc />
    public async ValueTask<ShopPaymentResult> TryPayAsync(ShopPurchase purchase)
    {
        foreach (var part in purchase.Price.Parts)
        {
            var result = await ShopPrices.GetExchange(part.Kind).TryPayAsync(purchase with { Price = part }).ConfigureAwait(false);
            if (result != ShopPaymentResult.Success)
            {
                purchase.FailedPart = part;
                await Items.UndoAsync(purchase).ConfigureAwait(false);
                return result;
            }
        }

        return ShopPaymentResult.Success;
    }

    /// <inheritdoc />
    public async ValueTask UndoAsync(ShopPurchase purchase)
    {
        await Items.UndoAsync(purchase).ConfigureAwait(false);
        if (purchase.Price.Money > 0)
        {
            await Zen.UndoAsync(purchase with { Price = new ShopPrice(purchase.Price.Money) }).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NotifySellerAsync(ShopPurchase purchase)
    {
        await Items.NotifySellerAsync(purchase).ConfigureAwait(false);
        await Zen.NotifySellerAsync(purchase).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask NotifyBuyerAsync(ShopPurchase purchase)
    {
        await Items.NotifyBuyerAsync(purchase).ConfigureAwait(false);
        await Zen.NotifyBuyerAsync(purchase).ConfigureAwait(false);
    }
}
