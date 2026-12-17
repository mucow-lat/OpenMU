// <copyright file="ShopBundleSplit.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerShopCurrencies;

using MUnique.OpenMU.DataModel.Configuration.Items;

/// <summary>
/// A bundle of which only a part was paid. The rest stays with the buyer, in the same item and slot.
/// </summary>
/// <param name="Bundle">The bundle of the buyer, which holds the rest. It's a single item, if only one piece is left.</param>
/// <param name="PaidPart">The new item with the paid pieces, in the inventory of the seller.</param>
/// <param name="OriginalDefinition">The definition of the bundle before it was split.</param>
/// <param name="OriginalLevel">The level of the bundle before it was split.</param>
/// <param name="OriginalDurability">The durability of the bundle before it was split.</param>
public sealed record ShopBundleSplit(Item Bundle, Item PaidPart, ItemDefinition OriginalDefinition, byte OriginalLevel, double OriginalDurability);
