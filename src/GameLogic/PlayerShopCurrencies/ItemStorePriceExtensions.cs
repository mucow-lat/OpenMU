// <copyright file="ItemStorePriceExtensions.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerShopCurrencies;

/// <summary>
/// Extensions to get and set the price of an item in a player shop.
/// </summary>
public static class ItemStorePriceExtensions
{
    /// <summary>
    /// The <see cref="Item.StorePrice"/> of an item which is shown in the store without a price, because its
    /// owner listens to offers. It can't be bought. -1 isn't used, because other code marks items with it.
    /// </summary>
    public const int OpenToOffersMark = -2;

    /// <summary>
    /// Determines whether the owner of the item listens to offers instead of asking a price.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the item is open to offers.</returns>
    public static bool IsOpenToOffers(this Item item) => item.StorePrice == OpenToOffersMark;

    /// <summary>
    /// Takes the price of the item away and marks it as open to offers.
    /// </summary>
    /// <param name="item">The item.</param>
    public static void SetOpenToOffers(this Item item)
    {
        item.SetStorePrice(null);
        item.StorePrice = OpenToOffersMark;
    }

    /// <summary>
    /// Determines whether other players see the item in the store: it has a price, or it's open to offers.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if the item is offered.</returns>
    public static bool IsOfferedInStore(this Item item) => item.GetStorePrice() is not null || item.IsOpenToOffers();

    /// <summary>
    /// Gets the price of the item in the player shop.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The price; <c>null</c>, if the item has no price.</returns>
    /// <remarks>
    /// An amount of 0 or less is treated as no price, so that such an item can't be bought for nothing.
    /// Setting a price never stores it, but a modified database could contain it.
    /// </remarks>
    public static ShopPrice? GetStorePrice(this Item item)
    {
        return item.StorePrice is { } amount and > 0
            ? new ShopPrice(
                amount,
                item.StorePriceItemDefinition,
                item.StorePriceCoinType,
                item.StorePriceMoney ?? 0,
                item.StorePriceSecondItemDefinition,
                item.StorePriceSecondAmount ?? 0)
            : null;
    }

    /// <summary>
    /// Sets or removes the price of the item in the player shop.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="price">The price; <c>null</c> removes the price.</param>
    public static void SetStorePrice(this Item item, ShopPrice? price)
    {
        item.StorePrice = price?.Amount;
        item.StorePriceItemDefinition = price?.PriceItem;
        item.StorePriceCoinType = price?.CoinType;
        item.StorePriceMoney = price is { Money: not 0 and var money } ? money : null;
        item.StorePriceSecondItemDefinition = price?.SecondItem;
        item.StorePriceSecondAmount = price is { SecondAmount: not 0 and var secondAmount } ? secondAmount : null;
    }
}
