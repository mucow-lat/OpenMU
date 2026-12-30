// <copyright file="DurabilityDecayPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Updates the durabilty of time-decaying items.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DurabilityDecayPlugIn_Name), Description = nameof(PlugInResources.DurabilityDecayPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D8F4A1C7-3B9E-4D2F-A6C5-1E7B8F3A9C2D")]
public class DurabilityDecayPlugIn : IPeriodicTaskPlugIn
{
    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        await gameContext.ForEachPlayerAsync(async player =>
        {
            if (player.SelectedCharacter != null
                && !player.PlayerState.CurrentState.IsDisconnectedOrFinished()
                && player.Attributes is { } attributes)
            {
                // MuCow 2026-12-30: a Moonstone Pendant worn out before it went at 0 may sit in the bag: it goes from
                // there too, without the need to wear it again.
                foreach (var wornOut in player.Inventory?.Items.Where(item => item.Durability == 0.0
                             && item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex
                             && item.Definition is { } definition
                             && new ItemIdentifier(definition.Number, definition.Group) == ItemConstants.MoonstonePendant).ToList() ?? [])
                {
                    await player.DestroyInventoryItemAsync(wornOut).ConfigureAwait(false);
                }

                foreach (var item in player.Inventory?.EquippedItems.Where(item => item.IsTimeDecaying()).ToList() ?? [])
                {
                    // MuCow 2026-11-23: the White Wizard's Wizard's Ring (level 0) goes at 0 durability, like the
                    // transformation rings: it can't be sold, stored, traded or repaired, so it had no way out of the
                    // inventory. One already worn down to 0 goes on its next tick too.
                    // MuCow 2026-12-03: the welcome Ring of Warrior (levels 1 and 2) wears down and goes at 0 as well,
                    // at the Wizard's Ring pace: dropped at its level it gives its prize, worn out it's gone.
                    // MuCow 2026-12-29: the Moonstone Pendant goes at 0 too: it can't be repaired, so one worn out
                    // was a dead item left in the inventory.
                    var wornItem = new ItemIdentifier(item.Definition!.Number, item.Definition.Group);
                    var goesAtZero = wornItem == ItemConstants.WizardsRing || wornItem == ItemConstants.MoonstonePendant;
                    if (item.Durability == 0.0 && goesAtZero)
                    {
                        await player.DestroyInventoryItemAsync(item).ConfigureAwait(false);
                        continue;
                    }

                    if (item.Durability > 0.0)
                    {
                        var identifier = new ItemIdentifier(item.Definition!.Number, item.Definition.Group);
                        var isTransformationRing = item.IsTransformationRing();
                        // mu-cow: wings wear outside the safezone only, as xMuPP CObjectManager::CharacterItemDurationDown.
                        if (attributes[Stats.IsInSafezone] < 1 || isTransformationRing)
                        {
                            double decrementWeight = identifier switch
                            {
                                var _ when isTransformationRing => 11.28, // 11.28 / 564 = 0.02
                                var itm when itm == ItemConstants.WizardsRing => 7,
                                var itm when itm == ItemConstants.MoonstonePendant => 6.3,
                                _ => 0.1,
                            };

                            var durationIncrease = attributes[Stats.JewelryAndWingsDurationIncrease];
                            if (durationIncrease == 0 || isTransformationRing)
                            {
                                durationIncrease = 1;
                            }

                            var decrement = decrementWeight / (player.GameContext.Configuration.HitsPerOneItemDurability * durationIncrease);
                            await player.DecreaseItemDurabilityAsync(item, decrement).ConfigureAwait(false);
                        }

                        if (item.Durability == 0.0 && (isTransformationRing || goesAtZero))
                        {
                            await player.DestroyInventoryItemAsync(item).ConfigureAwait(false);
                        }
                    }
                }
            }

            return;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // do nothing.
    }
}