// <copyright file="MissedAttackEffectTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// Tests that the elemental effects of a skill are only applied by an attack which lands.
/// </summary>
[TestFixture]
public class MissedAttackEffectTests
{
    /// <summary>
    /// Tests the effects of a player's skill.
    /// </summary>
    /// <param name="healthDamage">The damage to the health.</param>
    /// <param name="shieldDamage">The damage to the shield.</param>
    /// <param name="expected">If the effect is expected.</param>
    [TestCase(0u, 0u, false)]
    [TestCase(1u, 0u, true)]
    [TestCase(0u, 1u, true)]
    public async Task PlayerSkillAsync(uint healthDamage, uint shieldDamage, bool expected)
    {
        await using var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await using var target = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);
        var skill = new SkillEntry { Skill = CreateSkill() };

        var applied = await target.TryApplyElementalEffectsAsync(attacker, skill, new HitInfo(healthDamage, shieldDamage, default)).ConfigureAwait(false);

        Assert.That(applied, Is.EqualTo(expected));
    }

    /// <summary>
    /// Tests the effects of a monster's skill.
    /// </summary>
    /// <param name="healthDamage">The damage to the health.</param>
    /// <param name="expected">If the effect is expected.</param>
    [TestCase(0u, false)]
    [TestCase(1u, true)]
    public async Task MonsterSkillAsync(uint healthDamage, bool expected)
    {
        await using var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await using var target = await PlayerTestHelper.CreatePlayerAsync(attacker.GameContext).ConfigureAwait(false);

        var applied = await target.TryApplyElementalEffectsAsync(attacker, CreateSkill(), [], null, new HitInfo(healthDamage, 0, default)).ConfigureAwait(false);

        Assert.That(applied, Is.EqualTo(expected));
    }

    // Lightning pushes the target, always when it has no resistance: an effect without any randomness.
    private static Skill CreateSkill() => new() { ElementalModifierTarget = Stats.LightningResistance };
}
