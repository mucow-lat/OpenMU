// <copyright file="PlayerStorages.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using MUnique.OpenMU.Persistence;

/// <summary>
/// The item storages of a <see cref="Player"/>.
/// </summary>
internal sealed class PlayerStorages
{
    private readonly Player _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerStorages"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public PlayerStorages(Player player)
    {
        this._player = player;
    }

    /// <summary>
    /// Gets the inventory of the selected character.
    /// </summary>
    public IInventoryStorage? Inventory { get; private set; }

    /// <summary>
    /// Gets or sets the temporary storage, which holds the items put into the window of a crafting NPC
    /// (e.g. the chaos machine).
    /// </summary>
    public IStorage? TemporaryStorage { get; set; }

    /// <summary>
    /// Gets or sets the storage of the items offered in a trade. It's a storage of its own: the end of a
    /// trade clears it, which must never take the items of a crafting window with it.
    /// </summary>
    public IStorage? TradeStorage { get; set; }

    /// <summary>
    /// Gets the shop storage of the selected character.
    /// </summary>
    public IShopStorage? ShopStorage { get; private set; }

    /// <summary>
    /// Gets or sets the vault. It's set when the vault NPC is opened.
    /// </summary>
    public IStorage? Vault { get; set; }

    /// <summary>
    /// Gets or sets the backup of the inventory, which is created before a trade and while the dialog of a crafting NPC is open.
    /// </summary>
    public BackupItemStorage? BackupInventory { get; set; }

    /// <summary>
    /// Creates the storages for the selected character, when it entered the world.
    /// </summary>
    /// <param name="character">The selected character.</param>
    public void CreateForCharacter(Character character)
    {
        this.Inventory = new InventoryStorage(this._player, this._player.GameContext);
        this.ShopStorage = new ShopStorage(character);
        this.TemporaryStorage = new Storage(InventoryConstants.TemporaryStorageSize, new TemporaryItemStorage());
        this.TradeStorage = new Storage(InventoryConstants.TemporaryStorageSize, new TemporaryItemStorage());
        this.Vault = null; // vault storage is getting set when vault npc is opened.
    }

    /// <summary>
    /// Returns the items left in the window of a crafting NPC to the inventory, one by one: each goes
    /// to the first place it fits, and one which doesn't fit stays where it is.
    /// </summary>
    /// <returns>How many items went back, and the ones which are still in the temporary storage.</returns>
    public async ValueTask<(int Returned, IList<Item> Left)> ReturnCraftingItemsAsync()
    {
        if (this.Inventory is not { } inventory
            || this.TemporaryStorage is not { } temporaryStorage)
        {
            return (0, []);
        }

        var returned = 0;
        var left = new List<Item>();
        foreach (var item in temporaryStorage.Items.ToList())
        {
            // Not Storage.TryTakeAllAsync: when one item doesn't fit, it takes every item back out of
            // the inventory by its slot in the window - which is the slot of another item there.
            var slot = item.ItemSlot;
            await temporaryStorage.RemoveItemAsync(item).ConfigureAwait(false);
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                returned++;
            }
            else
            {
                await temporaryStorage.AddItemAsync(slot, item).ConfigureAwait(false);
                left.Add(item);
            }
        }

        return (returned, left);
    }

    /// <summary>
    /// Restores the temporary storage items placed in an NPC or trade dialog when player is disconnected.
    /// </summary>
    public async ValueTask RestoreTemporaryStorageItemsAsync()
    {
        try
        {
            if (this.Inventory is not { } inventory)
            {
                return;
            }

            if (this.BackupInventory is { } backupInventory)
            {
                // MuWeb: only a trade takes a backup of the inventory. One left without a trade (none is
                // expected any more) would roll the whole inventory back to the moment it was taken:
                // everything bought, dropped or opened since would vanish and everything sold would come
                // back - and the following saves fail, because the sold items are deleted in the database.
                if (this._player.TradingPartner is not null)
                {
                    await this.RestoreBackupInventoryAsync(inventory, backupInventory).ConfigureAwait(false);
                }
                else
                {
                    this._player.Logger.LogWarning(
                        "[Backup] Discarded a stale inventory backup of {Player} ({Count} items) when leaving the game; opened NPC: {Npc}.",
                        this._player.Name,
                        backupInventory.Items.Count,
                        this._player.OpenedNpc?.Definition.Number);
                    this.BackupInventory = null;
                }
            }

            this.TradeStorage = null;

            // The items of a crafting window aren't part of a trade nor of its backup, so they go back
            // whatever happened above.
            if (this.TemporaryStorage is not { ItemStorage.Items.Count: > 0 })
            {
                // Nothing to restore.
                this.TemporaryStorage = null;
                return;
            }

            var (returned, left) = await this.ReturnCraftingItemsAsync().ConfigureAwait(false);
            this._player.Logger.LogInformation("Returned {count} items from temporary storage to inventory for player {player}", returned, this._player.Name);
            foreach (var item in left)
            {
                // It's saved without a storage: still in the database, by this id.
                this._player.Logger.LogError(
                    "CRITICAL: Could not return item {item} of player {player} from the temporary storage to the full inventory. Item is lost. id: {itemid}",
                    item,
                    this._player.Name,
                    item.GetId());
            }

            this.TemporaryStorage = null;
        }
        catch (Exception ex)
        {
            this._player.Logger.LogError(ex, "Error returning items from temporary storage to inventory");
        }
    }

    private async ValueTask RestoreBackupInventoryAsync(IInventoryStorage inventory, BackupItemStorage backupInventory)
    {
        inventory.Clear();
        backupInventory.RestoreItemStates();
        foreach (var item in backupInventory.Items)
        {
            try
            {
                if (!await inventory.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false)
                    && !await inventory.AddItemAsync(item).ConfigureAwait(false))
                {
                    this._player.Logger.LogError("Failed to restore item {item} from backup inventory of player {player}.", item, this._player.Name);
                }
            }
            catch (Exception ex)
            {
                this._player.Logger.LogError(ex, "Error restoring item {item} from backup inventory of player {player}.", item, this._player.Name);
            }
        }

        inventory.ItemStorage.Money = backupInventory.Money;
        this.BackupInventory = null;
    }
}
