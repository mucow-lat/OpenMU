// -----------------------------------------------------------------------
// <copyright file="ItemModifyConsumeHandlerPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace MUnique.OpenMU.GameLogic.PlayerActions.ItemConsumeActions;

using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.Persistence;

/// <summary>
/// Consume handler to modify items which are specified by the target slot.
/// </summary>
public abstract class ItemModifyConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <summary>
    /// MuCow: the player whose jewel is being applied, while <see cref="ModifyItem"/> runs (it is
    /// synchronous, so a thread-static field holds it safely).
    /// </summary>
    [ThreadStatic]
    private static Player? modifyingPlayer;

    /// <summary>
    /// Gets or sets the percentage points MuCow adds to a jewel's success chance for a player (the shop's
    /// VIP); null for none. Read by the rolls of the level jewels (Soul) and of the Jewel of Life.
    /// </summary>
    public static Func<Player, int>? JewelSuccessBonus { get; set; }

    /// <summary>
    /// Gets the extra success percentage of the player applying the jewel now (<see cref="JewelSuccessBonus"/>).
    /// </summary>
    protected static int PlayerSuccessBonus => modifyingPlayer is { } player ? Math.Max(0, JewelSuccessBonus?.Invoke(player) ?? 0) : 0;

    /// <inheritdoc/>
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return false;
        }

        if (targetItem is null)
        {
            return false;
        }

        if (targetItem.ItemSlot <= InventoryConstants.LastEquippableItemSlotIndex)
        {
            // It shouldn't be possible to upgrade an equipped item.
            // The original server allowed this, however people managed to downgrade their maxed out weapons to +6 when some
            // visual bugs on the client occured :D Example: On the server side there is a jewel of bless on a certain slot,
            // but client shows a health potion. When the client then consumes the potion it would apply the bless to item slot 0.
            return false;
        }

        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        // MuCow: jewel results (Soul, Bless, Life, Harmony, refining stones) were not logged, so a
        // player's claim like "the Soul took my Life option" could not be checked afterwards.
        var before = targetItem.ToString();
        bool modified;
        modifyingPlayer = player;
        try
        {
            modified = this.ModifyItem(targetItem, player.PersistenceContext);
        }
        finally
        {
            modifyingPlayer = null;
        }

        if (!modified)
        {
            return false;
        }

        player.Logger.LogInformation(
            "[Joya] {Player} used {Jewel} on {Before} -> {After}",
            player,
            item.Definition?.Name.ValueInNeutralLanguage ?? item.ToString(),
            before,
            targetItem.ToString());

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);

        await player.InvokeViewPlugInAsync<IItemUpgradedPlugIn>(p => p.ItemUpgradedAsync(targetItem)).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Modifies the item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="persistenceContext">The persistence context.</param>
    /// <returns>Flag indicating whether the modification of the item occured.</returns>
    protected abstract bool ModifyItem(Item item, IContext persistenceContext);
}