// <copyright file="ShopPrice.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerShopCurrencies;

using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// The price of an item in a player shop.
/// </summary>
/// <param name="Amount">The amount: zen, pieces of the <paramref name="PriceItem"/> or account coins.</param>
/// <param name="PriceItem">The definition of the items with which the price is paid; <c>null</c>, if it's not paid with items.</param>
/// <param name="CoinType">The account coin type with which the price is paid; <c>null</c>, if it's not paid with account coins.</param>
/// <param name="Money">The zen which is paid in addition to the <paramref name="PriceItem"/>.</param>
/// <param name="SecondItem">The definition of a second kind of items, paid in addition to the <paramref name="PriceItem"/>.</param>
/// <param name="SecondAmount">The amount of pieces of the <paramref name="SecondItem"/>.</param>
public readonly record struct ShopPrice(
    int Amount,
    ItemDefinition? PriceItem = null,
    CashShopCoinType? CoinType = null,
    int Money = 0,
    ItemDefinition? SecondItem = null,
    int SecondAmount = 0)
{
    /// <summary>
    /// Gets a value indicating whether the price is paid with more than one currency, all of them together.
    /// </summary>
    public bool IsCombined => this.Money != 0 || this.SecondItem is not null || this.SecondAmount != 0;

    /// <summary>
    /// Gets the parts of the price, each with a single currency. The items come before the zen.
    /// </summary>
    public IReadOnlyList<ShopPrice> Parts
    {
        get
        {
            var parts = new List<ShopPrice>(3) { new(this.Amount, this.PriceItem, this.CoinType) };
            if (this.SecondItem is not null || this.SecondAmount != 0)
            {
                parts.Add(new ShopPrice(this.SecondAmount, this.SecondItem));
            }

            if (this.Money != 0)
            {
                parts.Add(new ShopPrice(this.Money));
            }

            return parts;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the parts fit together: only a price in items can have a second
    /// kind of items and zen, and every part asks for something.
    /// </summary>
    public bool IsWellFormed => !this.IsCombined
        || (this.Kind == ShopPriceKind.Item
            && this.Amount > 0
            && this.Money >= 0
            && this.SecondItem is null == (this.SecondAmount == 0)
            && this.SecondAmount >= 0
            && !IsSameItem(this.PriceItem, this.SecondItem));

    /// <summary>
    /// Gets the kind of the price.
    /// </summary>
    public ShopPriceKind Kind => this.PriceItem is not null
        ? ShopPriceKind.Item
        : this.CoinType is not null ? ShopPriceKind.AccountCoin : ShopPriceKind.Zen;

    /// <summary>
    /// Determines whether this price asks for the same as another one, in every part.
    /// </summary>
    /// <param name="other">The other price.</param>
    /// <returns><c>true</c>, if both prices are the same.</returns>
    public bool IsSamePrice(ShopPrice other)
    {
        return this.Amount == other.Amount
               && this.CoinType == other.CoinType
               && IsSameItem(this.PriceItem, other.PriceItem)
               && this.Money == other.Money
               && this.SecondAmount == other.SecondAmount
               && IsSameItem(this.SecondItem, other.SecondItem);
    }

    /// <summary>
    /// Determines whether two item definitions describe the same item, by group and number.
    /// </summary>
    /// <param name="left">The left definition.</param>
    /// <param name="right">The right definition.</param>
    /// <returns><c>true</c>, if both describe the same item.</returns>
    internal static bool IsSameItem(ItemDefinition? left, ItemDefinition? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        return left.Group == right.Group && left.Number == right.Number;
    }
}
