// <copyright file="DefaultDropGenerator.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using MUnique.OpenMU.DataModel.Configuration.Items;
using MUnique.OpenMU.GameLogic.Attributes;
using Nito.AsyncEx;

/// <summary>
/// The default drop generator.
/// </summary>
public class DefaultDropGenerator : IDropGenerator
{
    /// <summary>
    /// The amount of money which is dropped at least, and added to the gained experience.
    /// </summary>
    private const int BaseMoneyDrop = 7;
    private const int DropLevelMaxGap = 12;
    private const int SkillDropChancePercent = 50;

    private const byte DefaultMaxItemOptionLevelDrop = 3;
    private const byte MinItemOptionLevelDrop = 1;
    private const byte MaxItemOptionLevelDrop = 4;

    /// <summary>
    /// A re-usable list of drop item groups.
    /// </summary>
    private readonly List<DropItemGroup> _chanceDropGroups = new(64);
    private readonly List<DropItemGroup> _guaranteedDropGroups = new(16);

    private readonly AsyncLock _lock = new();
    private readonly IRandomizer _randomizer;
    private readonly IList<ItemDefinition> _ancientItems;
    private readonly IList<ItemDefinition> _droppableItems;
    private readonly IList<ItemDefinition>?[] _droppableItemsPerMonsterLevel = new IList<ItemDefinition>?[byte.MaxValue + 1];
    private readonly IList<ItemDefinition>?[] _droppableSocketItemsPerMonsterLevel = new IList<ItemDefinition>?[byte.MaxValue + 1];

    private readonly byte _maxItemOptionLevelDrop;

    /// <summary>
    /// Gets or sets the multiplier of the chance-based drop groups of a monster kill, for a server-wide
    /// drop event (1 = as configured). Each group keeps its share of the drops; past a total chance
    /// of 1, every kill drops. Guaranteed groups and the selection out of a box aren't affected.
    /// </summary>
    public static double ChanceMultiplier { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets the multiplier of the chance-based drop groups for the player of a kill (a bonus
    /// of that player: 1 = none), on top of <see cref="ChanceMultiplier"/>; null for none.
    /// </summary>
    public static Func<Player, double>? PlayerChanceMultiplier { get; set; }

    /// <summary>
    /// The player multiplier of the kill being generated (set under the lock).
    /// </summary>
    private double _playerMultiplier = 1.0;

    /// <summary>
    /// Gets or sets which drop groups drop on which map: given a group and the number of the map of the kill,
    /// false leaves the group out of that kill. Null (the default) lets every group drop everywhere.
    /// Set by the season's configuration at the start (e.g. a feather only on its map, quest items not in events).
    /// </summary>
    public static Func<DropItemGroup, short, bool>? MapFilter { get; set; }

    /// <summary>
    /// Gets or sets the chance of luck of the items a drop group gives, in place of the luck option's own
    /// chance: given a group, a chance between 0 and 1, or null to keep the option's. Null (the default)
    /// keeps it for every group. Set by the season's configuration at the start (e.g. a boss' ancient items).
    /// </summary>
    public static Func<DropItemGroup, double?>? LuckChance { get; set; }

    /// <summary>
    /// Gets or sets the chances of the excellent options after the first of the excellent items a drop
    /// group gives, in place of the excellent option's own chance and maximum: given a group, the chance
    /// of the second option, of the third if the second came, and so on; null keeps the option's.
    /// Null (the default) keeps it for every group. Set by the season's configuration at the start
    /// (e.g. a box with more options).
    /// </summary>
    public static Func<DropItemGroup, IReadOnlyList<double>?>? ExcellentOptionChances { get; set; }

    /// <summary>
    /// Gets or sets the weight of an item when a random item is chosen out of the possible ones (1 = as
    /// any other; 0.5 = half as often). Null (the default) gives every item the same weight. Set by the
    /// season's configuration at the start (e.g. the skill scrolls and orbs, which weighed as an armor piece).
    /// </summary>
    public static Func<ItemDefinition, double>? RandomItemWeight { get; set; }

    private readonly byte _excellentItemDropLevelDelta;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultDropGenerator" /> class.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="randomizer">The randomizer.</param>
    public DefaultDropGenerator(GameConfiguration config, IRandomizer randomizer)
    {
        this._excellentItemDropLevelDelta = config.ExcellentItemDropLevelDelta;
        this._randomizer = randomizer;
        this._maxItemOptionLevelDrop = IsValidOptionLevelDrop(config.MaximumItemOptionLevelDrop)
            ? config.MaximumItemOptionLevelDrop
            : DefaultMaxItemOptionLevelDrop;
        this._droppableItems = config.Items.Where(i => i.DropsFromMonsters).ToList();
        this._ancientItems = this._droppableItems.Where(
            i => i.PossibleItemSetGroups.Any(
                g => g.Options?.PossibleOptions.Any(
                    o => object.Equals(o.OptionType, ItemOptionTypes.AncientOption)) ?? false))
            .ToList();
    }

    /// <inheritdoc/>
    public async ValueTask<(IEnumerable<Item> Items, uint? Money)> GenerateItemDropsAsync(MonsterDefinition monster, int gainedExperience, Player player)
    {
        var character = player.SelectedCharacter;
        var map = player.CurrentMap?.Definition;
        if (map is null || character is null)
        {
            return ([], null);
        }

        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        this._guaranteedDropGroups.Clear();
        this._chanceDropGroups.Clear();

        if (monster.ObjectKind == NpcObjectKind.Destructible)
        {
            this.PartitionDropGroups(monster.DropItemGroups ?? [], map.Number);
        }
        else
        {
            this.PartitionDropGroups(monster.DropItemGroups ?? [], map.Number);
            this.PartitionDropGroups(character.DropItemGroups ?? [], map.Number, monster);
            this.PartitionDropGroups(map.DropItemGroups ?? [], map.Number, monster);
            this.PartitionDropGroups(await GetQuestItemGroupsAsync(player).ConfigureAwait(false) ?? [], map.Number, monster);
        }

        uint money = 0;
        this._playerMultiplier = PlayerChanceMultiplier?.Invoke(player) ?? 1.0;
        var (droppedItems, moneyResult) = this.GenerateDrops(monster, gainedExperience);
        this._playerMultiplier = 1.0;
        if (moneyResult > 0)
        {
            money = moneyResult;
        }

        this._guaranteedDropGroups.Clear();
        this._chanceDropGroups.Clear();
        return (droppedItems ?? Enumerable.Empty<Item>(), money > 0 ? money : null);
    }

    /// <inheritdoc/>
    public Item? GenerateItemDrop(DropItemGroup selectedGroup)
    {
        return this.GenerateItemDrop(selectedGroup, selectedGroup.PossibleItems);
    }

    /// <inheritdoc/>
    public (Item? Item, uint? Money, ItemDropEffect DropEffect) GenerateItemDrop(IEnumerable<DropItemGroup> groups)
    {
        var group = this.SelectRandomGroup(groups.OrderBy(group => group.Chance), 1.0);
        if (group is null)
        {
            return (null, null, ItemDropEffect.Undefined);
        }

        var dropEffect = ItemDropEffect.Undefined;
        if (group is ItemDropItemGroup itemDropItemGroup)
        {
            dropEffect = itemDropItemGroup.DropEffect;

            if (group.ItemType == SpecialItemType.Money)
            {
                return (null, (uint)itemDropItemGroup.MoneyAmount, dropEffect);
            }
        }

        return (this.GenerateItemDrop(group), null, dropEffect);
    }

    /// <summary>
    /// Gets a random item.
    /// </summary>
    /// <param name="monsterLevel">The monster level.</param>
    /// <param name="isSocketItem">If set to <c>true</c>, it selects only socket items; otherwise, only items without sockets.</param>
    /// <returns>A random item.</returns>
    protected Item? GenerateRandomItem(int monsterLevel, bool isSocketItem)
    {
        var possible = this.GetPossibleList(monsterLevel, isSocketItem);
        var item = this.GenerateRandomItem(possible);
        if (item is null)
        {
            return null;
        }

        item.Level = GetItemLevelByMonsterLevel(item.Definition!, monsterLevel);
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    /// <summary>
    /// Applies random options to the item.
    /// </summary>
    /// <param name="item">The item.</param>
    protected void ApplyRandomOptions(Item item)
    {
        foreach (var option in item.Definition!.PossibleItemOptions.Where(o =>
            o.AddsRandomly &&
            !o.PossibleOptions.Any(po => object.Equals(po.OptionType, ItemOptionTypes.Excellent))))
        {
            this.ApplyOption(item, option);
        }

        if (item.Definition.MaximumSockets > 0)
        {
            item.SocketCount = this._randomizer.NextInt(1, item.Definition.MaximumSockets + 1);
        }

        if (item.CanHaveSkill())
        {
            item.HasSkill = this._randomizer.NextRandomBool(SkillDropChancePercent);
        }
    }

    /// <summary>
    /// Gets a random excellent item.
    /// </summary>
    /// <param name="monsterLevel">The monster level, if it's a monster drop.</param>
    /// <param name="possibleItems">The possible items, if the drop is from an item box (e.g. box of kundun).</param>
    /// <returns>A random excellent item.</returns>
    protected Item? GenerateRandomExcellentItem(int monsterLevel = 0, ICollection<ItemDefinition>? possibleItems = null)
    {
        if (monsterLevel < this._excellentItemDropLevelDelta && possibleItems is null)
        {
            return null;
        }

        var possible = possibleItems ?? this.GetPossibleList(monsterLevel - this._excellentItemDropLevelDelta);

        // Socket items can't be excellent, so they are never selected for an excellent drop.
        var withoutSocketItems = possible?.Where(it => it.MaximumSockets == 0).ToList();
        var item = this.GenerateRandomItem(withoutSocketItems);
        if (item is null)
        {
            return null;
        }

        item.HasSkill = item.CanHaveSkill(); // every excellent item got skill

        this.AddRandomExcOptions(item);
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    /// <summary>
    /// Gets a random ancient item.
    /// </summary>
    /// <returns>A random ancient item.</returns>
    protected Item? GenerateRandomAncient()
    {
        var item = this.GenerateRandomItem(this._ancientItems);
        if (item is null)
        {
            return null;
        }

        item.HasSkill = item.CanHaveSkill(); // every ancient item got skill

        this.ApplyRandomAncientOption(item);
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    private static byte GetItemLevelByMonsterLevel(ItemDefinition itemDefinition, int monsterLevel)
    {
        return Math.Min((byte)((monsterLevel - itemDefinition.DropLevel) / 3), itemDefinition.MaximumItemLevel);
    }

    private static async ValueTask<IEnumerable<DropItemGroup>> GetQuestItemGroupsAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return [];
        }

        if (player.Party is { } party)
        {
            return await party.GetQuestDropItemGroupsAsync(player).ConfigureAwait(false);
        }

        return character.GetQuestDropItemGroups();
    }

    private static bool IsGroupRelevant(MonsterDefinition monsterDefinition, DropItemGroup group)
    {
        if (group.MinimumMonsterLevel.HasValue && monsterDefinition[Stats.Level] < group.MinimumMonsterLevel)
        {
            return false;
        }

        if (group.MaximumMonsterLevel.HasValue && monsterDefinition[Stats.Level] > group.MaximumMonsterLevel)
        {
            return false;
        }

        if (group.Monster is { } monster && !monster.Equals(monsterDefinition))
        {
            return false;
        }

        return true;
    }

    private static bool IsValidOptionLevelDrop(byte value)
        => value is >= MinItemOptionLevelDrop and <= MaxItemOptionLevelDrop;

    private static bool CanDropAtMonsterLevel(ItemDefinition itemDefinition, int monsterLevel)
    {
        if (itemDefinition.DropLevel > monsterLevel)
        {
            return false;
        }

        return itemDefinition.MaximumDropLevel is not { } maxDropLevel || monsterLevel <= maxDropLevel;
    }

    private (IList<Item>? Items, uint Money) GenerateDrops(MonsterDefinition monster, int gainedExperience)
    {
        uint money = 0;
        List<Item>? droppedItems = null;
        var remainingDrops = monster.NumberOfMaximumItemDrops;

        // Guaranteed groups.
        foreach (var group in this._guaranteedDropGroups)
        {
            if (remainingDrops <= 0)
            {
                break;
            }

            var item = this.GenerateItemDropOrMoney(monster, group, gainedExperience, out var droppedMoney);
            if (item is not null)
            {
                droppedItems ??= new List<Item>(monster.NumberOfMaximumItemDrops);
                droppedItems.Add(item);
            }

            if (droppedMoney is not null)
            {
                money += droppedMoney.Value;
            }

            remainingDrops--;
        }

        // Chance based groups.
        if (remainingDrops > 0 && this._chanceDropGroups.Count > 0)
        {
            double totalChance = 0;
            foreach (var group in this._chanceDropGroups)
            {
                totalChance += group.Chance;
            }

            var multiplier = Math.Max(ChanceMultiplier * this._playerMultiplier, 0);
            for (int i = 0; i < remainingDrops; i++)
            {
                var group = this.SelectRandomGroup(this._chanceDropGroups, totalChance, multiplier);
                if (group is null)
                {
                    continue;
                }

                var item = this.GenerateItemDropOrMoney(monster, group, gainedExperience, out var droppedMoney);
                if (item is not null)
                {
                    droppedItems ??= new List<Item>(monster.NumberOfMaximumItemDrops);
                    droppedItems.Add(item);
                }

                if (droppedMoney is not null)
                {
                    money += droppedMoney.Value;
                }
            }
        }

        return (droppedItems, money);
    }

    private void PartitionDropGroups(IEnumerable<DropItemGroup> groups, short mapNumber, MonsterDefinition? monster = null)
    {
        var mapFilter = MapFilter;
        foreach (var group in groups)
        {
            if (monster is not null && !IsGroupRelevant(monster, group))
            {
                continue;
            }

            if (mapFilter is not null && !mapFilter(group, mapNumber))
            {
                continue;
            }

            if (group.Chance >= 1.0)
            {
                this._guaranteedDropGroups.Add(group);
            }
            else
            {
                this._chanceDropGroups.Add(group);
            }
        }
    }

    private Item? GenerateItemDrop(DropItemGroup selectedGroup, ICollection<ItemDefinition> possibleItems)
    {
        var item = selectedGroup.ItemType switch
        {
            SpecialItemType.Ancient => this.GenerateRandomAncient(),
            SpecialItemType.Excellent => this.GenerateRandomExcellentItem(possibleItems: possibleItems),
            _ => this.GenerateRandomItem(possibleItems),
        };

        if (item is null)
        {
            return null;
        }

        if (item.Durability == 0)
        {
            item.Durability = item.GetMaximumDurabilityOfOnePiece();
        }

        if (selectedGroup is ItemDropItemGroup itemDropItemGroup)
        {
            item.Level = (byte)this._randomizer.NextInt(itemDropItemGroup.MinimumLevel, itemDropItemGroup.MaximumLevel + 1);
        }
        else if (selectedGroup.ItemLevel is { } itemLevel)
        {
            item.Level = itemLevel;
        }
        else
        {
            // no level defined, so it stays at 0.
        }

        item.Level = Math.Min(item.Level, item.Definition!.MaximumItemLevel);
        this.ApplyGroupLuck(item, selectedGroup);
        this.ApplyGroupExcellentOptions(item, selectedGroup);

        return item;
    }

    private void ApplyOption(Item item, ItemOptionDefinition option)
    {
        for (int i = 0; i < option.MaximumOptionsPerItem; i++)
        {
            if (this._randomizer.NextRandomBool(option.AddChance))
            {
                var remainingOptions = option.PossibleOptions.Where(possibleOption => item.ItemOptions.All(link => link.ItemOption != possibleOption));
                var newOption = remainingOptions.SelectRandom(this._randomizer);
                if (newOption is null)
                {
                    break;
                }

                var itemOptionLink = new ItemOptionLink
                {
                    ItemOption = newOption,
                    Level = newOption.LevelDependentOptions
                        .Select(ldo => ldo.Level)
                        .Concat(newOption.LevelDependentOptions.Count > 0 ? [1] : []) // For base def/dmg opts level 1 is not an ItemOptionOfLevel entry
                        .Distinct()
                        .Where(l => l <= this._maxItemOptionLevelDrop)
                        .DefaultIfEmpty(0)
                        .SelectRandom(),
                };
                item.ItemOptions.Add(itemOptionLink);
            }
        }
    }

    private Item? GenerateRandomItem(ICollection<ItemDefinition>? possibleItems)
    {
        if (possibleItems is null || possibleItems.Count == 0)
        {
            return null;
        }

        if (possibleItems.Any(definition => !definition.IsActive))
        {
            possibleItems = possibleItems.Where(definition => definition.IsActive).ToList();
            if (possibleItems.Count == 0)
            {
                return null;
            }
        }

        var item = new TemporaryItem
        {
            Definition = this.SelectRandomItemDefinition(possibleItems),
        };

        this.ApplyRandomOptions(item);

        return item;
    }

    private ItemDefinition SelectRandomItemDefinition(ICollection<ItemDefinition> possibleItems)
    {
        if (RandomItemWeight is not { } weightOf)
        {
            return possibleItems.ElementAt(this._randomizer.NextInt(0, possibleItems.Count));
        }

        var total = possibleItems.Sum(definition => Math.Max(0, weightOf(definition)));
        if (total <= 0)
        {
            return possibleItems.ElementAt(this._randomizer.NextInt(0, possibleItems.Count));
        }

        var roll = this._randomizer.NextDouble() * total;
        foreach (var definition in possibleItems)
        {
            roll -= Math.Max(0, weightOf(definition));
            if (roll < 0)
            {
                return definition;
            }
        }

        return possibleItems.Last();
    }

    private void ApplyRandomAncientOption(Item item)
    {
        var ancientSet = item.Definition?.PossibleItemSetGroups
            .Where(g => g!.Options?.PossibleOptions.Any(o => object.Equals(o.OptionType, ItemOptionTypes.AncientOption)) ?? false)
            .SelectRandom(this._randomizer);
        if (ancientSet is null)
        {
            return;
        }

        var itemOfSet = ancientSet.Items.First(i => object.Equals(i.ItemDefinition, item.Definition));
        item.ItemSetGroups.Add(itemOfSet);

        // For example: +5str or +10str.
        if (itemOfSet.BonusOption is { } bonusOption)
        {
            var bonusOptionLink = new ItemOptionLink();
            bonusOptionLink.ItemOption = bonusOption;
            bonusOptionLink.Level = bonusOption.LevelDependentOptions.Select(o => o.Level).SelectRandom();
            item.ItemOptions.Add(bonusOptionLink);
        }
    }

    private void AddRandomExcOptions(Item item)
    {
        var excellentOptions = item.Definition!.PossibleItemOptions.FirstOrDefault(
            o => o.PossibleOptions.Any(p => object.Equals(p.OptionType, ItemOptionTypes.Excellent)));

        if (excellentOptions is null)
        {
            return;
        }

        var existingOptionCount = item.ItemOptions.Count(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent));

        for (int i = existingOptionCount; i < excellentOptions.MaximumOptionsPerItem; i++)
        {
            if (i == 0)
            {
                // The first option is always added without a chance
                var newOption = excellentOptions.PossibleOptions.SelectRandom(this._randomizer);
                if (newOption is not null)
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = newOption });
                    existingOptionCount++;
                }

                continue;
            }

            if (this._randomizer.NextRandomBool(excellentOptions.AddChance))
            {
                var newOption = excellentOptions.PossibleOptions.SelectRandom(this._randomizer);
                while (item.ItemOptions.Any(o => object.Equals(o.ItemOption, newOption)))
                {
                    newOption = excellentOptions.PossibleOptions.SelectRandom(this._randomizer);
                }

                if (newOption is not null)
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = newOption });
                }
            }
        }
    }

    private Item? GenerateItemDropOrMoney(MonsterDefinition monster, DropItemGroup selectedGroup, int gainedExperience, out uint? droppedMoney)
    {
        droppedMoney = null;

        if (selectedGroup.PossibleItems?.Count > 0)
        {
            return this.GenerateItemFromGroup(monster, selectedGroup);
        }

        var item = this.GenerateSpecialItem(monster, selectedGroup);
        if (item is null && selectedGroup.ItemType == SpecialItemType.Money)
        {
            droppedMoney = (uint)(gainedExperience + BaseMoneyDrop);
        }

        if (item is not null)
        {
            this.ApplyGroupLuck(item, selectedGroup);
        }

        return item;
    }

    /// <summary>
    /// Rolls the luck of an item again with the chance <see cref="LuckChance"/> gives its group, if any.
    /// </summary>
    private void ApplyGroupLuck(Item item, DropItemGroup group)
    {
        if (LuckChance?.Invoke(group) is not { } chance
            || item.Definition?.PossibleItemOptions
                .SelectMany(o => o.PossibleOptions)
                .FirstOrDefault(o => object.Equals(o.OptionType, ItemOptionTypes.Luck)) is not { } luck)
        {
            return;
        }

        foreach (var link in item.ItemOptions.Where(l => object.Equals(l.ItemOption?.OptionType, ItemOptionTypes.Luck)).ToList())
        {
            item.ItemOptions.Remove(link);
        }

        if (this._randomizer.NextRandomBool(chance))
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = luck });
        }
    }

    /// <summary>
    /// Rolls the excellent options after the first of an excellent item again with the chances
    /// <see cref="ExcellentOptionChances"/> gives its group, if any.
    /// </summary>
    private void ApplyGroupExcellentOptions(Item item, DropItemGroup group)
    {
        if (ExcellentOptionChances?.Invoke(group) is not { } chances
            || item.Definition?.PossibleItemOptions.FirstOrDefault(
                o => o.PossibleOptions.Any(p => object.Equals(p.OptionType, ItemOptionTypes.Excellent))) is not { } excellentOptions)
        {
            return;
        }

        var links = item.ItemOptions.Where(l => object.Equals(l.ItemOption?.OptionType, ItemOptionTypes.Excellent)).ToList();
        if (links.Count == 0)
        {
            return;
        }

        foreach (var extra in links.Skip(1))
        {
            item.ItemOptions.Remove(extra);
        }

        foreach (var chance in chances)
        {
            var remaining = excellentOptions.PossibleOptions.Where(o => item.ItemOptions.All(l => l.ItemOption != o)).ToList();
            if (remaining.Count == 0 || !this._randomizer.NextRandomBool(chance))
            {
                break;
            }

            item.ItemOptions.Add(new ItemOptionLink { ItemOption = remaining.SelectRandom(this._randomizer)! });
        }
    }

    private Item? GenerateItemFromGroup(MonsterDefinition monster, DropItemGroup selectedGroup)
    {
        var isDropSpecificForMonster = monster.DropItemGroups.Contains(selectedGroup);
        if (isDropSpecificForMonster)
        {
            return this.GenerateItemDrop(selectedGroup, selectedGroup.PossibleItems!);
        }

        var monsterLevel = (int)monster[Stats.Level];
        var isJewel = selectedGroup.ItemType == SpecialItemType.Jewel;

        var filteredPossibleItems = selectedGroup.PossibleItems!
            .Where(it => CanDropAtMonsterLevel(it, monsterLevel)
                         && (isJewel || it.DropLevel == 0 || it.DropLevel > monsterLevel - DropLevelMaxGap))
            .ToList();

        return this.GenerateItemDrop(selectedGroup, filteredPossibleItems);
    }

    private Item? GenerateSpecialItem(MonsterDefinition monster, DropItemGroup selectedGroup)
    {
        var monsterLevel = (int)monster[Stats.Level];
        return selectedGroup.ItemType switch
        {
            SpecialItemType.Ancient => this.GenerateRandomAncient(),
            SpecialItemType.Excellent => this.GenerateRandomExcellentItem(monsterLevel),
            SpecialItemType.RandomItem => this.GenerateRandomItem(monsterLevel, false),
            SpecialItemType.SocketItem => this.GenerateRandomItem(monsterLevel, true),
            _ => null,
        };
    }

    private DropItemGroup? SelectRandomGroup(IEnumerable<DropItemGroup> groups, double totalChance, double multiplier = 1.0)
    {
        // With a multiplier, the roll shrinks instead of every chance growing; past a multiplied total
        // of 1 it spans the total, as without one: each group keeps its share.
        var remainingThreshold = this._randomizer.NextDouble();
        if (totalChance * multiplier > 1.0)
        {
            remainingThreshold *= totalChance;
        }
        else if (multiplier > 0 && multiplier != 1.0)
        {
            remainingThreshold /= multiplier;
        }
        else if (multiplier <= 0)
        {
            return null;
        }

        foreach (var group in groups)
        {
            if (remainingThreshold > group.Chance)
            {
                remainingThreshold -= group.Chance;
            }
            else
            {
                return group;
            }
        }

        return null;
    }

    private IList<ItemDefinition>? GetPossibleList(int monsterLevel, bool isSocketItem = false)
    {
        if (monsterLevel is < byte.MinValue or > byte.MaxValue)
        {
            return null;
        }

        var cache = isSocketItem ? this._droppableSocketItemsPerMonsterLevel : this._droppableItemsPerMonsterLevel;
        return cache[monsterLevel]
            ??= (from it in this._droppableItems
                 where CanDropAtMonsterLevel(it, monsterLevel)
                       && (it.DropLevel > monsterLevel - DropLevelMaxGap)
                       && (it.MaximumSockets > 0) == isSocketItem
                 select it).ToList();
    }
}