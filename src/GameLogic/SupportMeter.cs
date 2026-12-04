// <copyright file="SupportMeter.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using System.Runtime.CompilerServices;
using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.GameLogic.Attributes;

/// <summary>
/// What a support player's skills did (mu-cow): the health their heals restored, the damage their
/// defense buffs (Greater Defense) took off the hits on whoever has them, and the damage their damage
/// buffs (Greater Damage) added to the hits of whoever has them. A server sets the hooks to show it
/// to the player; without them nothing is measured.
/// The buffs' parts are worked out at the hit: the defense buff's, as the damage the hit would have
/// done without it minus what it did at the defense step; the damage buff's, as its bonus; each then
/// goes through the multipliers that follow (skill, excellent, double damage, reductions), not the
/// flat bonuses, which don't depend on the buff.
/// </summary>
public static class SupportMeter
{
    /// <summary>The player who cast each buff effect, while the effect lives.</summary>
    private static readonly ConditionalWeakTable<MagicEffect, Player> Casters = new();

    /// <summary>
    /// Gets or sets the hook of a heal: the healer, the healed one, the health restored (up to its
    /// maximum) and the health the heal could restore.
    /// </summary>
    public static Action<Player, IAttackable, float, float>? Healed { get; set; }

    /// <summary>
    /// Gets or sets the hook of a hit softened by a defense buff: the buff's caster, the one hit and
    /// the damage the buff took off.
    /// </summary>
    public static Action<Player, IAttackable, float>? Absorbed { get; set; }

    /// <summary>
    /// Gets or sets the hook of a hit made stronger by a damage buff: the buff's caster, the one
    /// hitting and the damage the buff added.
    /// </summary>
    public static Action<Player, IAttackable, float>? Boosted { get; set; }

    /// <summary>
    /// Gets or sets the hook of a defense or damage buff cast: the caster and the target.
    /// </summary>
    public static Action<Player, IAttackable>? Buffed { get; set; }

    /// <summary>
    /// Gets a value indicating whether the buffs' parts are measured at the hits.
    /// </summary>
    public static bool MeasuresHits => Absorbed is not null || Boosted is not null;

    /// <summary>
    /// Keeps the caster of a buff effect, when it raises the defense or the damage at the hit.
    /// </summary>
    /// <param name="effect">The effect.</param>
    /// <param name="caster">Who cast it.</param>
    /// <param name="target">Who got it.</param>
    internal static void Cast(MagicEffect effect, IAttacker caster, IAttackable target)
    {
        if (caster is not Player player
            || (Absorbed is null && Boosted is null && Buffed is null)
            || !effect.PowerUpElements.Any(e => e.Target == Stats.GreaterDefenseBonus || e.Target == Stats.GreaterDamageBonus))
        {
            return;
        }

        // Cast over a running one, the list keeps the running effect with the new power-ups (or with
        // its own, when they were stronger: then the cast was refused and its caster keeps it).
        if (!target.MagicEffectList.TryGetEffect(effect.Id, out var live)
            || !live.PowerUpElements.Select(e => e.Element).SequenceEqual(effect.PowerUpElements.Select(e => e.Element)))
        {
            return;
        }

        Casters.AddOrUpdate(live, player);
        Buffed?.Invoke(player, target);
    }

    /// <summary>
    /// Tells the hooks the damage a defense buff took off a hit, shared among the casters of the
    /// effects raising the defense, by each one's part of it.
    /// </summary>
    /// <param name="defender">The one hit.</param>
    /// <param name="damage">The damage the buffs took off.</param>
    internal static void Absorb(IAttackable defender, float damage)
    {
        if (Absorbed is { } hook && damage > 0)
        {
            Share(defender, Stats.GreaterDefenseBonus, damage, hook);
        }
    }

    /// <summary>
    /// Tells the hooks the damage a damage buff added to a hit, shared as <see cref="Absorb"/>.
    /// </summary>
    /// <param name="attacker">The one hitting.</param>
    /// <param name="damage">The damage the buffs added.</param>
    internal static void Boost(IAttackable attacker, float damage)
    {
        if (Boosted is { } hook && damage > 0)
        {
            Share(attacker, Stats.GreaterDamageBonus, damage, hook);
        }
    }

    private static void Share(IAttackable owner, AttributeDefinition stat, float damage, Action<Player, IAttackable, float> hook)
    {
        var effects = owner.MagicEffectList.GetActiveEffectsSnapshot();
        float total = 0;
        foreach (var effect in effects)
        {
            foreach (var element in effect.PowerUpElements)
            {
                if (element.Target == stat)
                {
                    total += Math.Max(0, element.Element.Value);
                }
            }
        }

        if (total <= 0)
        {
            return;
        }

        foreach (var effect in effects)
        {
            if (!Casters.TryGetValue(effect, out var caster))
            {
                // Not a player's (an NPC's buff, as the Elf Soldier's): nobody to tell.
                continue;
            }

            float part = 0;
            foreach (var element in effect.PowerUpElements)
            {
                if (element.Target == stat)
                {
                    part += Math.Max(0, element.Element.Value);
                }
            }

            if (part > 0)
            {
                hook(caster, owner, damage * part / total);
            }
        }
    }
}
