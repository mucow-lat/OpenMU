// <copyright file="CraftingDialogBackupInventoryTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.ItemCrafting;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.NPC;
using MUnique.OpenMU.GameLogic.PlayerActions;
using MUnique.OpenMU.GameLogic.PlayerActions.Items;
using MUnique.OpenMU.GameLogic.PlayerActions.Trade;

/// <summary>
/// Tests for the backup of the inventory which is taken when a crafting NPC (Chaos Goblin, Pet
/// Trainer, ...) is opened, and restored when the player disconnects before the mix.
/// </summary>
[TestFixture]
public class CraftingDialogBackupInventoryTests
{
    private const int GainedMoney = 1000;

    /// <summary>
    /// Verifies that what the player gains after closing the crafting dialog without a mix is kept
    /// on a disconnect, rather than rolled back to when the dialog was opened.
    /// </summary>
    [Test]
    public async ValueTask GainsAfterClosingTheCraftingDialogSurviveADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        var loot = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(loot).ConfigureAwait(false), Is.True);
        inventory.Money = GainedMoney;

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items, Does.Contain(loot));
            Assert.That(inventory.Money, Is.EqualTo(GainedMoney));
        });
    }

    /// <summary>
    /// Verifies that an item left in the machine when its dialog was closed is returned to the
    /// inventory on a disconnect.
    /// </summary>
    [Test]
    public async ValueTask ItemLeftInTheMachineIsReturnedOnADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that a disconnect while the crafting dialog is still open returns the item in the
    /// machine to the inventory, without any backup of the inventory.
    /// </summary>
    [Test]
    public async ValueTask DisconnectWhileTheCraftingDialogIsOpenReturnsTheMachineItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);
        Assert.That(player.BackupInventory, Is.Null);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that what is done while the crafting dialog is open (the Chaos Goblin is a merchant,
    /// too) is kept on a disconnect: a sold or dropped item doesn't come back, a bought item and the
    /// money stay.
    /// </summary>
    [Test]
    public async ValueTask ChangesWithTheCraftingDialogOpenSurviveADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var sold = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(sold).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);

        await InventoryOf(player).RemoveItemAsync(sold).ConfigureAwait(false);
        var bought = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(bought).ConfigureAwait(false), Is.True);
        inventory.Money = GainedMoney;

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items, Does.Not.Contain(sold));
            Assert.That(inventory.Items, Does.Contain(bought));
            Assert.That(inventory.Money, Is.EqualTo(GainedMoney));
        });
    }

    /// <summary>
    /// Verifies that closing a crafting dialog after a map change (which is allowed while the dialog
    /// is open and already puts the player back into the world) still drops its backup, so that a
    /// later disconnect doesn't roll the inventory back.
    /// </summary>
    [Test]
    public async ValueTask ClosingTheCraftingDialogAfterAMapChangeDropsTheBackupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await ChangeMapAsync(player).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        var loot = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(loot).ConfigureAwait(false), Is.True);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(inventory.Items, Does.Contain(loot));
        });
    }

    /// <summary>
    /// Verifies that a backup without a trade (none is taken any more, but one would roll the inventory
    /// back) is discarded on a disconnect: what was gained stays, what was sold
    /// doesn't come back.
    /// </summary>
    [Test]
    public async ValueTask StaleBackupIsDiscardedOnADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var sold = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(sold).ConfigureAwait(false), Is.True);
        player.BackupInventory = new BackupItemStorage(inventory);

        await InventoryOf(player).RemoveItemAsync(sold).ConfigureAwait(false);
        var loot = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(loot).ConfigureAwait(false), Is.True);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(inventory.Items, Does.Contain(loot));
            Assert.That(inventory.Items, Does.Not.Contain(sold));
        });
    }

    /// <summary>
    /// Verifies that closing the crafting dialog puts the items which are still in the machine back
    /// into the inventory.
    /// </summary>
    [Test]
    public async ValueTask ClosingTheCraftingDialogReturnsTheMachineItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var first = CreateItem();
        var second = CreateItem();
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, first).ConfigureAwait(false), Is.True);
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(1, second).ConfigureAwait(false), Is.True);

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items, Does.Contain(first));
            Assert.That(inventory.Items, Does.Contain(second));
            Assert.That(first.ItemSlot, Is.Not.EqualTo(second.ItemSlot));
            Assert.That(TemporaryStorageOf(player).Items, Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that the cancel of a trade neither takes the items out of the machine nor the player
    /// out of the crafting dialog: they are still there, and go back to the inventory on a disconnect.
    /// </summary>
    [Test]
    public async ValueTask TradeCancelLeavesTheMachineItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(TemporaryStorageOf(player).Items, Does.Contain(ingredient));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        });

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that the end of a trade only clears the storage of the trade, not the one of the machine.
    /// </summary>
    [Test]
    public async ValueTask EndOfATradeLeavesTheMachineStorageAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);

        // An item which is in the machine's storage while a trade is open (e.g. it didn't fit into the inventory).
        var leftover = CreateItem();
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, leftover).ConfigureAwait(false), Is.True);

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(TemporaryStorageOf(player).Items, Does.Contain(leftover));
        });

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(item => ReferenceEquals(item, leftover)), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that an item which doesn't fit into a full inventory when the crafting dialog closes
    /// stays in the machine, once, is still there when the dialog opens again, and goes back to the
    /// inventory when there is room.
    /// </summary>
    [Test]
    public async ValueTask ItemWhichDoesNotFitStaysInTheMachineAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var filler = new List<Item>();
        for (var i = 0; i < 1000; i++)
        {
            var item = CreateItem();
            if (!await InventoryOf(player).AddItemAsync(item).ConfigureAwait(false))
            {
                break;
            }

            filler.Add(item);
        }

        Assert.That(filler, Is.Not.Empty);
        var ingredient = CreateItem();
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, ingredient).ConfigureAwait(false), Is.True);

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items, Does.Not.Contain(ingredient));
            Assert.That(inventory.Items, Has.Count.EqualTo(filler.Count));
            Assert.That(TemporaryStorageOf(player).GetItem(0), Is.SameAs(ingredient));
        });

        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        Assert.That(TemporaryStorageOf(player).Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));

        await InventoryOf(player).RemoveItemAsync(filler[0]).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
            Assert.That(TemporaryStorageOf(player).Items, Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that a disconnect in the middle of a trade gives back the offered item (by the backup
    /// of the inventory) and the item which was still in the machine's storage, each of them once.
    /// </summary>
    [Test]
    public async ValueTask DisconnectDuringATradeReturnsOfferedAndMachineItemsOnceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var offered = CreateItem();
        const byte offeredSlot = 20;
        Assert.That(await InventoryOf(player).AddItemAsync(offeredSlot, offered).ConfigureAwait(false), Is.True);
        await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, offeredSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        Assert.That(player.TradeStorage!.Items, Does.Contain(offered));

        var leftover = CreateItem();
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, leftover).ConfigureAwait(false), Is.True);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items.Count(item => ReferenceEquals(item, offered)), Is.EqualTo(1));
            Assert.That(inventory.Items.Count(item => ReferenceEquals(item, leftover)), Is.EqualTo(1));
            Assert.That(inventory.Items, Has.Count.EqualTo(2));
            Assert.That(InventoryOf(partner).ItemStorage.Items, Is.Empty);
        });
    }

    private static async ValueTask ChangeMapAsync(Player player)
    {
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.ChangingMap).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
    }

    private static async ValueTask PutIntoTheMachineAsync(Player player, Item item)
    {
        await InventoryOf(player).RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, item).ConfigureAwait(false), Is.True);
    }

    private static IInventoryStorage InventoryOf(Player player)
    {
        return player.Inventory ?? throw new AssertionException("The player has no inventory.");
    }

    private static IStorage TemporaryStorageOf(Player player)
    {
        return player.TemporaryStorage ?? throw new AssertionException("The player has no temporary storage.");
    }

    private static NonPlayerCharacter CreateCraftingNpc()
    {
        var definition = new Mock<MonsterDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.ItemCraftings).Returns(new List<ItemCrafting> { new() });
        definition.Object.NpcWindow = NpcWindow.ChaosMachine;
        return new NonPlayerCharacter(null!, definition.Object, null!);
    }

    private static Item CreateItem()
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = new ItemDefinition { Width = 1, Height = 1, Durability = 1 };
        item.Object.Durability = 1;
        return item.Object;
    }
}
