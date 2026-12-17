// <copyright file="InactiveEquipmentTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using Moq;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Attributes;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// Tests that the equipment a character wears without meeting its requirements, e.g. after a reset,
/// gives nothing until the requirements are met.
/// </summary>
[TestFixture]
public class InactiveEquipmentTest
{
    private const ushort ItemSkillId = 1;
    private const int BaseStrength = 28;
    private const float ItemDefense = 50;

    /// <summary>
    /// Tests that an item whose requirement is met works from the start.
    /// </summary>
    [Test]
    public async ValueTask CompliantItemIsActiveAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.BaseStrength, BaseStrength)]).ConfigureAwait(false);

        AssertActive(player, 0, true);
        Assert.That(player.Attributes![Stats.DefenseBase], Is.EqualTo(ItemDefense));
        Assert.That(player.SkillList!.ContainsSkill(ItemSkillId), Is.True);
    }

    /// <summary>
    /// Tests that an item gives no powers until the stat is reached.
    /// </summary>
    [Test]
    public async ValueTask ItemWaitsForStatAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.TotalStrength, BaseStrength + 10)]).ConfigureAwait(false);

        AssertActive(player, 0, false);
        Assert.That(player.Attributes![Stats.DefenseBase], Is.Zero);

        // As in the original, the skill only needs the weapon to be worn.
        Assert.That(player.SkillList!.ContainsSkill(ItemSkillId), Is.True);

        player.Attributes[Stats.BaseStrength] += 9;
        AssertActive(player, 0, false);

        player.Attributes[Stats.BaseStrength] += 1;
        AssertActive(player, 0, true);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(ItemDefense));
        Assert.That(player.SkillList.ContainsSkill(ItemSkillId), Is.True);
    }

    /// <summary>
    /// Tests that an item waits for the required level.
    /// </summary>
    [Test]
    public async ValueTask ItemWaitsForLevelAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.Level, 180)]).ConfigureAwait(false);

        AssertActive(player, 0, false);
        player.Attributes![Stats.Level] = 180;
        AssertActive(player, 0, true);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(ItemDefense));
    }

    /// <summary>
    /// Tests that an inactive item keeps its movement speed, because the client moves by what is worn.
    /// </summary>
    [Test]
    public async ValueTask InactiveItemKeepsMovementSpeedAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.TotalStrength, BaseStrength + 10, Stats.MovementSpeed, 17)]).ConfigureAwait(false);

        AssertActive(player, 0, false);
        Assert.That(player.Attributes![Stats.MovementSpeed], Is.EqualTo(17));
    }

    /// <summary>
    /// Tests that inactive wings still let their wearer fly, so that he can enter (and stay in) Icarus.
    /// </summary>
    [Test]
    public async ValueTask InactiveItemKeepsFlyingAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.Level, 180, Stats.CanFly, 1)]).ConfigureAwait(false);

        AssertActive(player, 0, false);
        Assert.That(player.Attributes![Stats.CanFly], Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that an inactive Dinorant lets its rider fly, without the damage it gives when it's active.
    /// </summary>
    [Test]
    public async ValueTask InactiveDinorantOnlyFliesAsync()
    {
        var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.Level, 110, Stats.IsDinorantEquipped, 1)]).ConfigureAwait(false);

        AssertActive(player, 0, false);
        Assert.That(player.Attributes![Stats.CanFly], Is.EqualTo(1));
        Assert.That(player.Attributes[Stats.IsDinorantEquipped], Is.Zero);
    }

    /// <summary>
    /// Tests that worn items work without their requirements while the rule is off, and that a refresh
    /// applies it when it's switched.
    /// </summary>
    [Test]
    public async ValueTask RuleCanBeSwitchedAsync()
    {
        var isRuleOn = false;
        InventoryStorage.WornItemsNeedRequirements = () => isRuleOn;
        try
        {
            var player = await CreatePlayerWearingAsync(c => [CreateItem(c, 0, Stats.Level, 180)]).ConfigureAwait(false);
            AssertActive(player, 0, true);
            Assert.That(player.Attributes![Stats.DefenseBase], Is.EqualTo(ItemDefense));

            isRuleOn = true;
            await player.Inventory!.AsInventoryStorage!.RefreshActiveItemsAsync().ConfigureAwait(false);
            AssertActive(player, 0, false);
            Assert.That(player.Attributes[Stats.DefenseBase], Is.Zero);

            isRuleOn = false;
            await player.Inventory.AsInventoryStorage.RefreshActiveItemsAsync().ConfigureAwait(false);
            AssertActive(player, 0, true);
            Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(ItemDefense));
        }
        finally
        {
            InventoryStorage.WornItemsNeedRequirements = null;
        }
    }

    /// <summary>
    /// Tests that a change of the durability doesn't wake an inactive item up, and that taking it off
    /// doesn't take the skill of another equipped item away.
    /// </summary>
    [Test]
    public async ValueTask InactiveItemStaysInactiveAsync()
    {
        var player = await CreatePlayerWearingAsync(c =>
        [
            CreateItem(c, 0, Stats.TotalStrength, BaseStrength),
            CreateItem(c, 1, Stats.TotalStrength, BaseStrength + 10),
        ]).ConfigureAwait(false);
        var inactive = player.Inventory!.GetItem(1)!;

        await player.Inventory.AsInventoryStorage!.RaiseEquippedItemsChangedAsync(inactive, true).ConfigureAwait(false);
        AssertActive(player, 1, false);
        Assert.That(player.Attributes![Stats.DefenseBase], Is.EqualTo(ItemDefense));

        await player.Inventory.RemoveItemAsync(inactive).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(ItemDefense));
        Assert.That(player.SkillList!.ContainsSkill(ItemSkillId), Is.True);
    }

    /// <summary>
    /// Tests that the bonus of one item counts for the requirement of another one, whatever their order.
    /// </summary>
    [Test]
    public async ValueTask BonusOfOtherItemCountsAsync()
    {
        var player = await CreatePlayerWearingAsync(c =>
        [
            CreateItem(c, 0, Stats.TotalStrength, BaseStrength + 10),
            CreateItem(c, 1, Stats.TotalStrength, BaseStrength, Stats.TotalStrength, 10),
        ]).ConfigureAwait(false);

        AssertActive(player, 0, true);
        AssertActive(player, 1, true);
    }

    /// <summary>
    /// Tests that an item stops working when the one which gave it the required stat is taken off, and works
    /// again when it's back.
    /// </summary>
    [Test]
    public async ValueTask ItemStopsWithoutBonusAsync()
    {
        var player = await CreatePlayerWearingAsync(c =>
        [
            CreateItem(c, 0, Stats.TotalStrength, BaseStrength + 10),
            CreateItem(c, 1, Stats.TotalStrength, BaseStrength, Stats.TotalStrength, 10),
        ]).ConfigureAwait(false);
        var ring = player.Inventory!.GetItem(1)!;

        await player.Inventory.RemoveItemAsync(ring).ConfigureAwait(false);
        AssertActive(player, 0, false);
        Assert.That(player.Attributes![Stats.DefenseBase], Is.Zero);

        await player.Inventory.AddItemAsync(1, ring).ConfigureAwait(false);
        AssertActive(player, 0, true);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(ItemDefense));
        Assert.That(player.Attributes[Stats.TotalStrength], Is.EqualTo(BaseStrength + 10));
    }

    /// <summary>
    /// Tests that items which give each other the required stat stay active, and wake up together.
    /// </summary>
    [Test]
    public async ValueTask ItemsSustainEachOtherAsync()
    {
        var player = await CreatePlayerWearingAsync(c =>
        [
            CreateItem(c, 0, Stats.TotalStrength, BaseStrength + 10, Stats.TotalStrength, 10),
            CreateItem(c, 1, Stats.TotalStrength, BaseStrength + 10, Stats.TotalStrength, 10),
        ]).ConfigureAwait(false);
        AssertActive(player, 0, true);
        AssertActive(player, 1, true);

        player.Attributes![Stats.BaseStrength] -= 11;
        AssertActive(player, 0, false);
        AssertActive(player, 1, false);
        Assert.That(player.Attributes[Stats.TotalStrength], Is.EqualTo(BaseStrength - 11));

        player.Attributes[Stats.BaseStrength] += 11;
        AssertActive(player, 0, true);
        AssertActive(player, 1, true);
        Assert.That(player.Attributes[Stats.TotalStrength], Is.EqualTo(BaseStrength + 20));
    }

    private static void AssertActive(Player player, byte slot, bool expected)
    {
        Assert.That(player.Inventory!.AsInventoryStorage!.IsItemActive(player.Inventory.GetItem(slot)!), Is.EqualTo(expected));
    }

    private static async ValueTask<Player> CreatePlayerWearingAsync(Func<CharacterClass, Item[]> createItems)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Mock.Get(player.GameContext.Configuration).Setup(c => c.ItemStatProfiles).Returns(TestItemStatProfiles.Configuration.ItemStatProfiles);
        var character = PlayerTestHelper.CreateCharacter(player.GameContext);
        foreach (var item in createItems(character.CharacterClass!))
        {
            character.Inventory!.Items.Add(item);
        }

        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return player;
    }

    private static Item CreateItem(CharacterClass characterClass, byte slot, AttributeDefinition required, int value, AttributeDefinition? bonus = null, float bonusValue = ItemDefense)
    {
        var skill = new Mock<Skill>();
        skill.SetupAllProperties();
        skill.Object.Number = (short)ItemSkillId;
        skill.Setup(s => s.QualifiedCharacters).Returns(new List<CharacterClass> { characterClass });

        var powerUp = new Mock<ItemBasePowerUpDefinition>();
        powerUp.SetupAllProperties();
        powerUp.Object.TargetAttribute = bonus ?? Stats.DefenseBase;
        powerUp.Object.BaseValue = bonusValue;

        var definition = new Mock<ItemDefinition>();
        definition.SetupAllProperties();
        definition.Object.Skill = skill.Object;
        definition.Object.Width = 1;
        definition.Object.Height = 1;
        definition.Object.Durability = 1;
        definition.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition> { powerUp.Object });
        definition.Setup(d => d.Requirements).Returns(new List<AttributeRequirement> { new() { Attribute = required, MinimumValue = value } });
        definition.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());

        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = definition.Object;
        item.Object.ItemSlot = slot;
        item.Object.HasSkill = true;
        item.Object.Durability = 1;
        return item.Object;
    }
}
