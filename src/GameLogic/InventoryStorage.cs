// <copyright file="InventoryStorage.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using System.Threading;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel;
using MUnique.OpenMU.GameLogic.Attributes;
using MUnique.OpenMU.GameLogic.Views.World;
using MUnique.OpenMU.PlugIns;
using static MUnique.OpenMU.DataModel.InventoryConstants;

/// <summary>
/// The storage of an inventory of a player, which also contains equippable slots. This class also manages the powerups which get created by equipped items.
/// </summary>
public class InventoryStorage : Storage, IInventoryStorage
{
    private static readonly AttributeDefinition[] RequiredStats =
    [
        Stats.TotalStrength,
        Stats.TotalAgility,
        Stats.TotalVitality,
        Stats.TotalEnergy,
        Stats.TotalLeadership,
    ];

    private readonly IGameContext _gameContext;

    private readonly Player _player;

    /// <summary>
    /// mu-cow: the equipped items whose level or stat requirements aren't met (a reset takes the stats,
    /// not the equipment), as the original's m_IsValidItem. They give nothing but their movement speed and flying.
    /// The set is replaced, never changed.
    /// </summary>
    private volatile IReadOnlySet<Item> _inactiveItems = new HashSet<Item>();

    private int _isRefreshing;

    private volatile bool _isRefreshRequested;

    /// <summary>
    /// Initializes a new instance of the <see cref="InventoryStorage" /> class.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="context">The game context.</param>
    public InventoryStorage(Player player, IGameContext context)
        : base(
            GetInventorySize(0),
            EquippableSlotsCount,
            0,
            new ItemStorageAdapter(player.SelectedCharacter?.Inventory ?? throw Error.NotInitializedProperty(player, "SelectedCharacter.Inventory"), FirstEquippableItemSlotIndex, player.InventorySize))
    {
        this._player = player;
        this.EquippedItemsChanged += async eventArgs => await this.UpdateItemsOnChangeAsync(eventArgs.Item, eventArgs.IsEquipped).ConfigureAwait(false);
        this._gameContext = context;

        if (player.SelectedCharacter.InventoryExtensions > 0)
        {
            var extensions = new List<Storage>(player.SelectedCharacter.InventoryExtensions);

            var sizePerExtension = RowsOfOneExtension * RowSize;
            for (int i = 0; i < player.SelectedCharacter.InventoryExtensions; i++)
            {
                var offset = FirstExtensionItemSlotIndex + (i * sizePerExtension);
                var extension = new Storage(sizePerExtension, 0, offset, this.ItemStorage);
                extensions.Add(extension);
            }

            this.Extensions = extensions;
        }

        this.InitializePowerUps();
    }

    /// <summary>
    /// Gets or sets whether worn items need their level and stats to work; without it, they do. When the
    /// answer changes, <see cref="RefreshActiveItemsAsync"/> applies it to a player who is in the game.
    /// </summary>
    public static Func<bool>? WornItemsNeedRequirements { get; set; }

    /// <summary>
    /// Gets or sets what is called when other equipped items than before are inactive, for the view.
    /// </summary>
    public static Func<Player, ValueTask>? InactiveItemsChanged { get; set; }

    /// <inheritdoc/>
    public event AsyncEventHandler<ItemEventArgs>? EquippedItemsChanged;

    /// <summary>
    /// Gets the equipped items which give nothing, because their requirements aren't met.
    /// </summary>
    public IEnumerable<Item> InactiveItems => this._inactiveItems;

    /// <summary>
    /// Adds the next inventory extension while the character plays (MuWeb's inventory blocks, bought in
    /// its shop), as the constructor builds them on selecting the character. The caller raises
    /// <see cref="Character.InventoryExtensions"/> first.
    /// </summary>
    /// <returns>Whether an extension was added.</returns>
    public bool AddExtension()
    {
        var count = this.Extensions.Count();
        if (count >= MaximumNumberOfExtensions || count >= this._player.SelectedCharacter!.InventoryExtensions)
        {
            return false;
        }

        var sizePerExtension = RowsOfOneExtension * RowSize;
        var offset = FirstExtensionItemSlotIndex + (count * sizePerExtension);
        this.Extensions = this.Extensions.Append(new Storage(sizePerExtension, 0, offset, this.ItemStorage)).ToList();
        (this.ItemStorage as ItemStorageAdapter)?.SetItemSlotCount(this._player.InventorySize);
        return true;
    }

    /// <inheritdoc/>
    public IEnumerable<Item> EquippedItems
    {
        get
        {
            for (int i = FirstEquippableItemSlotIndex; i <= LastEquippableItemSlotIndex; i++)
            {
                if (this.ItemArray[i] is not null)
                {
                    yield return this.ItemArray[i]!;
                }
            }
        }
    }

    /// <inheritdoc/>
    public Item? EquippedAmmunitionItem
    {
        get
        {
            if (this.ItemArray[LeftHandSlot] is { } leftItem && (leftItem.Definition?.IsAmmunition ?? false))
            {
                return leftItem;
            }

            if (this.ItemArray[RightHandSlot] is { } rightItem && (rightItem.Definition?.IsAmmunition ?? false))
            {
                return rightItem;
            }

            return null;
        }
    }

    /// <inheritdoc />
    /// <remarks>Additionally we need to make a temporary item persistent with the context of the player.</remarks>
    public override async ValueTask<bool> AddItemAsync(byte slot, Item item)
    {
        Item? convertedItem = null;
        if (item is TemporaryItem temporaryItem)
        {
            convertedItem = temporaryItem.MakePersistent(this._player.PersistenceContext);
        }

        var success = await base.AddItemAsync(slot, convertedItem ?? item).ConfigureAwait(false);
        if (!success && convertedItem != null)
        {
            this._player.PersistenceContext.Detach(convertedItem);
        }

        if (success)
        {
            var isEquippedItem = this.IsWearingSlot(slot);
            if (isEquippedItem && this.EquippedItemsChanged is { } eventHandler)
            {
                await eventHandler(new ItemEventArgs(convertedItem ?? item, true)).ConfigureAwait(false);
            }
        }

        return success;
    }

    /// <inheritdoc />
    public override async ValueTask RemoveItemAsync(Item item)
    {
        var isEquippedItem = this.IsWearingSlot(item.ItemSlot);
        await base.RemoveItemAsync(item).ConfigureAwait(false);
        if (isEquippedItem && this.EquippedItemsChanged is { } eventHandler)
        {
            await eventHandler(new ItemEventArgs(item, false)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Raises the <see cref="EquippedItemsChanged"/> event.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="isEquipped">Whether <paramref name="item"/> is equipped or not.</param>
    /// <param name="hasDurabilityFactorChanged">Whether <paramref name="item"/>'s durability factor has changed or not.</param>
    /// <returns>True, if successful.</returns>
    public ValueTask RaiseEquippedItemsChangedAsync(Item item, bool isEquipped, bool hasDurabilityFactorChanged = false)
    {
        return this.EquippedItemsChanged?.Invoke(new ItemEventArgs(item, isEquipped, hasDurabilityFactorChanged)) ?? ValueTask.CompletedTask;
    }

    /// <summary>
    /// Determines whether an equipped item gives its powers, i.e. the character has the level and the
    /// stats which the item requires.
    /// </summary>
    /// <param name="item">The equipped item.</param>
    /// <returns><c>true</c>, if the item gives its powers; otherwise, <c>false</c>.</returns>
    public bool IsItemActive(Item item) => !this._inactiveItems.Contains(item);

    /// <summary>
    /// Determines again which equipped items are active. To be called when the level, a stat or the
    /// equipment of the character has changed.
    /// </summary>
    public async ValueTask RefreshActiveItemsAsync()
    {
        this._isRefreshRequested = true;

        // Switching an item changes stats, which calls this method again: that's left to the running call.
        // The result doesn't depend on which items were active before, so the second pass finds no change;
        // the limit is just a safety net.
        for (var pass = 0; pass < 5 && this._isRefreshRequested; pass++)
        {
            if (Interlocked.Exchange(ref this._isRefreshing, 1) == 1)
            {
                return;
            }

            List<Item> changedItems;
            try
            {
                this._isRefreshRequested = false;
                changedItems = this.SwitchItems();
            }
            finally
            {
                Interlocked.Exchange(ref this._isRefreshing, 0);
            }

            if (changedItems.Count == 0)
            {
                continue;
            }

            if (changedItems.FirstOrDefault(i => i.IsTrainablePet() && i.ItemSlot == RightHandSlot) is { } attackPet)
            {
                if (this.IsItemActive(attackPet))
                {
                    await this._player.ResetPetBehaviorAsync().ConfigureAwait(false);
                }
                else
                {
                    this._player.RemovePetCommandManager();
                }
            }

            if (InactiveItemsChanged is { } inactiveItemsChanged)
            {
                await inactiveItemsChanged(this._player).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Switches the power-ups of the items which became active or inactive.
    /// </summary>
    /// <returns>The switched items.</returns>
    private List<Item> SwitchItems()
    {
        if (this._player.Attributes is not { } attributes)
        {
            return [];
        }

        var previous = this._inactiveItems;
        var equippedItems = this.EquippedItems.ToList();
        if (previous.Count == 0 && equippedItems.All(i => this.MeetsRequirements(i)))
        {
            return [];
        }

        var current = this.FindInactiveItems(equippedItems, equippedItems.Where(this.IsItemActive).ToList());
        var changedItems = equippedItems.Where(i => previous.Contains(i) != current.Contains(i)).ToList();
        this._inactiveItems = current;
        if (changedItems.Count == 0)
        {
            return changedItems;
        }

        foreach (var item in changedItems)
        {
            this.RemovePowerUps(item);
            attributes.ItemPowerUps.Add(item, this.CreatePowerUps(item, attributes));
        }

        this.UpdateSetPowerUps();
        return changedItems;
    }

    /// <summary>
    /// Finds the items whose requirements aren't met, as the original does: all equipped items count at first,
    /// then the ones which fail are taken out, with their bonuses, until the rest holds. So items which
    /// give each other the required stats stay active.
    /// </summary>
    /// <param name="equippedItems">The equipped items.</param>
    /// <param name="countedItems">The items whose bonuses are included in the current stats of the player.</param>
    /// <returns>The inactive items.</returns>
    private HashSet<Item> FindInactiveItems(IReadOnlyCollection<Item> equippedItems, IReadOnlyCollection<Item> countedItems)
    {
        var inactiveItems = new HashSet<Item>();
        var attributes = this._player.Attributes!;
        var countedBonuses = this.GetStatBonuses(countedItems);
        while (true)
        {
            var activeItems = equippedItems.Where(i => !inactiveItems.Contains(i)).ToList();
            var bonuses = this.GetStatBonuses(activeItems);
            var failingItems = activeItems
                .Where(i => !this.MeetsRequirements(i, a => attributes[a] - countedBonuses.GetValueOrDefault(a) + bonuses.GetValueOrDefault(a)))
                .ToList();
            if (failingItems.Count == 0)
            {
                return inactiveItems;
            }

            inactiveItems.UnionWith(failingItems);
        }
    }

    /// <summary>
    /// Gets what the items and their sets add to the stats which items may require.
    /// </summary>
    private Dictionary<AttributeDefinition, float> GetStatBonuses(IReadOnlyCollection<Item> items)
    {
        // An attribute system which holds nothing but the power-ups; creating them adds them to it.
        using var bonuses = new AttributeSystem([], [], []);
        var factory = this._gameContext.ItemPowerUpFactory;
        var powerUps = items.SelectMany(i => factory.GetPowerUps(i, bonuses))
            .Concat(factory.GetSetPowerUps(items, bonuses, this._gameContext.Configuration))
            .ToList();
        var result = RequiredStats.ToDictionary(stat => stat, stat => bonuses[stat]);

        // They listen to elements of the configuration, which outlive them.
        powerUps.ForEach(p => p.Dispose());
        return result;
    }

    private bool MeetsRequirements(Item item, Func<AttributeDefinition, float>? getValue = null)
    {
        return item.Definition is null
            || WornItemsNeedRequirements?.Invoke() is false
            || this._player.CompliesAttributeRequirements(item, getValue);
    }

    private IReadOnlyList<PowerUpWrapper> CreatePowerUps(Item item, AttributeSystem attributes)
    {
        var factory = this._gameContext.ItemPowerUpFactory;
        return (this.IsItemActive(item) ? factory.GetPowerUps(item, attributes) : factory.GetTravelPowerUps(item, attributes)).ToList();
    }

    private void RemovePowerUps(Item item)
    {
        if (this._player.Attributes!.ItemPowerUps.Remove(item, out var itemPowerUps))
        {
            foreach (var powerUp in itemPowerUps)
            {
                powerUp.Dispose();
            }
        }
    }

    private bool IsWearingSlot(int slot)
    {
        return slot >= FirstEquippableItemSlotIndex && slot <= LastEquippableItemSlotIndex;
    }

    private async ValueTask UpdateItemsOnChangeAsync(Item item, bool isEquipped)
    {
        this._player.OnAppearanceChanged();

        await this._player.ForEachWorldObserverAsync<IAppearanceChangedPlugIn>(
            p => p.AppearanceChangedAsync(this._player, item, isEquipped),
            false).ConfigureAwait(false); // in my tests it was not needed to send the appearance to the own players client.

        if (this._player.Attributes is null)
        {
            return;
        }

        // The stats change in between, with the bonuses of the item and its set only partly switched:
        // the active items are determined at the end.
        var wasInactive = this._inactiveItems.Contains(item);
        var isRefreshHeld = Interlocked.Exchange(ref this._isRefreshing, 1) == 0;
        try
        {
            this.RemovePowerUps(item);

            var itemAdded = this.EquippedItems.Contains(item);
            if (!itemAdded && wasInactive)
            {
                this._inactiveItems = this._inactiveItems.Where(i => i != item).ToHashSet();
            }

            this.UpdateSetPowerUps();

            if (itemAdded)
            {
                this._player.Attributes.ItemPowerUps.Add(item, this.CreatePowerUps(item, this._player.Attributes));

                // reset player equipped ammunition amount
                if (this.EquippedAmmunitionItem is { } ammoItem)
                {
                    this._player.Attributes[Stats.AmmunitionAmount] = (float)ammoItem.Durability;
                }
            }
        }
        finally
        {
            if (isRefreshHeld)
            {
                Interlocked.Exchange(ref this._isRefreshing, 0);
            }
        }

        await this.RefreshActiveItemsAsync().ConfigureAwait(false);
        if (wasInactive && !this.EquippedItems.Contains(item) && InactiveItemsChanged is { } inactiveItemsChanged)
        {
            await inactiveItemsChanged(this._player).ConfigureAwait(false);
        }
    }

    private void InitializePowerUps()
    {
        if (this._player.Attributes is null)
        {
            throw new InvalidOperationException("The player's AttributeSystem is not set yet.");
        }

        foreach (var powerUp in this._player.Attributes.ItemPowerUps.Values.SelectMany(p => p).ToList())
        {
            powerUp.Dispose();
        }

        var factory = this._gameContext?.ItemPowerUpFactory;
        if (factory != null)
        {
            var equippedItems = this.EquippedItems.ToList();
            this._inactiveItems = this.FindInactiveItems(equippedItems, []);
            foreach (var item in equippedItems)
            {
                this._player.Attributes.ItemPowerUps.Add(item, this.CreatePowerUps(item, this._player.Attributes));
            }

            this.UpdateSetPowerUps();
        }
        else
        {
            this._player.Logger.LogError("item power up factory not available during initialization of the inventory.");
        }
    }

    private void UpdateSetPowerUps()
    {
        if (this._player.Attributes is null)
        {
            throw new InvalidOperationException("The players AttributeSystem is not set yet.");
        }

        if (this._player.Attributes.ItemSetPowerUps is not null)
        {
            foreach (var powerUp in this._player.Attributes.ItemSetPowerUps)
            {
                powerUp.Dispose();
            }
        }

        var factory = this._gameContext.ItemPowerUpFactory;
        this._player.Attributes.ItemSetPowerUps = factory.GetSetPowerUps(this.EquippedItems.Where(this.IsItemActive), this._player.Attributes, this._player.GameContext.Configuration).ToList();
    }
}
