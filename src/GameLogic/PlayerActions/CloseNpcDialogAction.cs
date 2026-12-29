// <copyright file="CloseNpcDialogAction.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlayerActions;

using MUnique.OpenMU.GameLogic.Properties;
using MUnique.OpenMU.GameLogic.Views.Inventory;
using MUnique.OpenMU.GameLogic.Views.NPC;

/// <summary>
/// Action to close a npc dialog.
/// </summary>
public class CloseNpcDialogAction
{
    private const short ChaosGoblinNumber = 238;

    /// <summary>
    /// Closes the currently opened npc dialog.
    /// </summary>
    /// <param name="player">The player who wants to close the dialog.</param>
    public async ValueTask CloseNpcDialogAsync(Player player)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var npc = player.OpenedNpc;

        // MuWeb: a map change is allowed while a dialog is opened (some NPCs warp), and it leaves the
        // player in the world with the NPC still set. Its close request then can't advance the state
        // any more, but it must still close the NPC - otherwise the backup of a crafting NPC stays
        // and the next logout rolls the inventory back to the moment the dialog was opened.
        if (npc != null
            && (await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false)
                || player.PlayerState.CurrentState == PlayerState.EnteredWorld))
        {
            player.Logger.LogDebug($"Player {player.SelectedCharacter?.Name} closes NPC {player.OpenedNpc}");
            player.OpenedNpc = null;
            player.Vault = null;
            if (npc.Definition.ItemCraftings.Any())
            {
                // The backup which was taken when the crafting dialog opened only guards a disconnect while
                // it's open. Kept beyond, a disconnect would roll the inventory back to that moment, losing or
                // duplicating everything since. Items left in the machine are returned through the temporary
                // storage instead.
                player.BackupInventory = null;
            }

            await this.ReturnCraftingItemsAsync(player).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<INpcDialogClosedPlugIn>(p => p.DialogClosedAsync(npc.Definition)).ConfigureAwait(false);
            if (npc.Definition.Number == ChaosGoblinNumber)
            {
                try
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    player.Logger.LogInformation("Saving changes after closing the chaos goblin ...");
                    await player.SaveProgressAsync().ConfigureAwait(false);
                    player.Logger.LogInformation("Saved changes after closing the chaos goblin ...");
                }
                catch (Exception ex)
                {
                    player.Logger.LogError(ex, "Couldn't save changes after closing the chaos goblin for player {player}", player);
                }
            }
        }
        else
        {
            player.Logger.LogDebug($"Dialog of NPC {player.OpenedNpc} could not be closed by player {player.SelectedCharacter?.Name} because the player has the wrong state {player.PlayerState}");
        }
    }

    /// <summary>
    /// MuWeb: the items which are still in the window of a crafting NPC go back to the inventory when
    /// it closes. The client asks to take them out first, but a window which closes another way
    /// (or a client which lost track of them) must not leave them behind.
    /// </summary>
    private async ValueTask ReturnCraftingItemsAsync(Player player)
    {
        if (player.TemporaryStorage?.Items.Any() != true)
        {
            return;
        }

        try
        {
            var (returned, left) = await player.ReturnCraftingItemsAsync().ConfigureAwait(false);
            player.Logger.LogInformation(
                "Returned {Returned} items of the crafting window to the inventory of {Player} when its dialog closed; {Left} didn't fit and stay in the window.",
                returned,
                player.Name,
                left.Count);
            if (returned > 0)
            {
                await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(p => p.UpdateInventoryListAsync()).ConfigureAwait(false);
            }

            if (left.Count > 0)
            {
                // They go back when the player leaves the game, or show up again in the window.
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryFull)).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Couldn't return the items of the crafting window of {Player}", player.Name);
        }
    }
}