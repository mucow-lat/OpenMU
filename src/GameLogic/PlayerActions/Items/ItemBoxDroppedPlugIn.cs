// <copyright file="ItemBoxDroppedPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerActions.Items;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.GameLogic.Views.Character;
using MUnique.OpenMU.Pathfinding;
using MUnique.OpenMU.PlugIns;
using static MUnique.OpenMU.GameLogic.PlugIns.IItemDropPlugIn;

/// <summary>
/// This plugin handles the drop of an item box, e.g. box of kundun.
/// </summary>
[PlugIn]
[Display(Name = nameof(MUnique.OpenMU.GameLogic.Properties.PlugInResources.ItemBoxDroppedPlugIn_Name), Description = nameof(MUnique.OpenMU.GameLogic.Properties.PlugInResources.ItemBoxDroppedPlugIn_Description), ResourceType = typeof(MUnique.OpenMU.GameLogic.Properties.PlugInResources))]
[Guid("3D15D55D-EEFE-4B5F-89B1-6934AB3F0BEE")]
public sealed class ItemBoxDroppedPlugIn : IItemDropPlugIn
{
    /// <summary>
    /// Gets or sets how many of the item a box gives: given the box and the item it gives, the number
    /// of copies dropped. Null (the default) drops one. Set by the season's configuration at the start
    /// (e.g. two jewels from a high box).
    /// </summary>
    public static Func<Item, Item, int>? ItemCount { get; set; }

    /// <summary>
    /// Gets or sets what is called when a box was opened: the player, the box, the item it gave (null for
    /// zen or nothing), how many of it, and the zen; null for nothing. E.g. for an audit log.
    /// </summary>
    public static Action<Player, Item, Item?, int, uint?>? Opened { get; set; }

    /// <summary>
    /// How long only who opened the box can pick up what it gave (MuCow, 2026-12-27: the drop had no owners,
    /// so anybody standing by took it, e.g. the Gemstones of a Box of Kundun; stackable items skip even
    /// the usual priority of the owner). After this time anybody can take it, like a boss' reward.
    /// </summary>
    private static readonly TimeSpan OwnersOnlyFor = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async ValueTask HandleItemDropAsync(Player player, Item sourceItem, Point target, ItemDropArguments cancelArgs)
    {
        if (sourceItem.Definition!.DropItems.Count <= 0
            || sourceItem.Definition!.DropItems.Where(di => di.SourceItemLevel == sourceItem.Level) is not { } itemDropGroups)
        {
            return;
        }

        cancelArgs.WasHandled = true;
        if (itemDropGroups.Any(g => g.RequiredCharacterLevel > player.Level))
        {
            cancelArgs.Success = false;
            var requiredLevel = itemDropGroups.Max(g => g.RequiredCharacterLevel);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemBoxRequiresLevel), requiredLevel).ConfigureAwait(false);
            return;
        }

        cancelArgs.Success = true;
        var (item, droppedMoneyAmount, dropEffect) = player.GameContext.DropGenerator.GenerateItemDrop(itemDropGroups);
        if (droppedMoneyAmount is not null)
        {
            var droppedMoney = new DroppedMoney(droppedMoneyAmount.Value, player.Position, player.CurrentMap!);
            await player.CurrentMap!.AddAsync(droppedMoney).ConfigureAwait(false);
        }

        if (item is not null)
        {
            var owners = player.GetAsEnumerable().ToList();
            var droppedItem = new DroppedItem(item, player.Position, player.CurrentMap!, player, owners) { OwnersOnly = true, OwnersOnlyFor = OwnersOnlyFor };
            await player.CurrentMap!.AddAsync(droppedItem).ConfigureAwait(false);

            var count = ItemCount?.Invoke(sourceItem, item) ?? 1;
            for (var i = 1; i < count; i++)
            {
                var copy = new TemporaryItem();
                copy.AssignValues(item);
                await player.CurrentMap!.AddAsync(new DroppedItem(copy, player.Position, player.CurrentMap!, player, owners) { OwnersOnly = true, OwnersOnlyFor = OwnersOnlyFor }).ConfigureAwait(false);
            }
        }

        try
        {
            Opened?.Invoke(player, sourceItem, item, item is null ? 0 : ItemCount?.Invoke(sourceItem, item) ?? 1, droppedMoneyAmount);
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "Unexpected error after opening the box {Box}.", sourceItem);
        }

        if (dropEffect is not ItemDropEffect.Undefined)
        {
            await this.ShowDropEffectAsync(player, dropEffect).ConfigureAwait(false);
        }
    }

    private async ValueTask ShowDropEffectAsync(Player player, ItemDropEffect dropEffect)
    {
        if (dropEffect == ItemDropEffect.Swirl)
        {
            await player.InvokeViewPlugInAsync<IShowEffectPlugIn>(p => p.ShowEffectAsync(player, IShowEffectPlugIn.EffectType.Swirl)).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowItemDropEffectPlugIn>(p => p.ShowEffectAsync(dropEffect, player.Position)).ConfigureAwait(false);
        }
    }
}