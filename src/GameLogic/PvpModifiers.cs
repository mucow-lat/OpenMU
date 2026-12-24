// <copyright file="PvpModifiers.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using MUnique.OpenMU.AttributeSystem;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.DataModel.Entities;

/// <summary>
/// Modifiers of the fights between players (mu-cow): a server can shape, per hit, what a player's
/// attack does to another player without touching what it does to monsters. Everything here applies
/// on top of the original formulas, at their end: the gear, the buffs, the pets and the skills still
/// count as they do. Without a hook set, nothing changes.
/// </summary>
public static class PvpModifiers
{
    /// <summary>
    /// Gets or sets the modifiers of a hit of a player, their pet or their summoned monster on a
    /// player: called once per hit, before the chance to hit is rolled. A <c>default</c> result (all
    /// zeros) leaves the hit as it is.
    /// </summary>
    public static Func<Player, Player, SkillEntry?, PvpHitSource, PvpHit>? For { get; set; }

    /// <summary>
    /// Gets or sets the factor of what a player's regeneration skill (Heal) restores on another
    /// player; 0 or 1 for the original. The heal on oneself stays.
    /// </summary>
    public static Func<Player, Player, SkillEntry, float>? HealScale { get; set; }

    /// <summary>
    /// Gets or sets the factor of the power-ups of a player's buff skill (e.g. Greater Defense) on
    /// the target it is cast on (the caster, a party member, a monster); 0 or 1 for the original.
    /// Asked each time the effect is applied, so a change counts from the next cast.
    /// </summary>
    public static Func<Player, IAttackable, Skill, float>? BuffScale { get; set; }

    /// <summary>
    /// Gets or sets the factors of the duration and the chance of a player's skill effect on
    /// players (freeze, stun, ...); <c>default</c>, 0 or 1 for the original. Applied when the
    /// skill's power-ups are created, so a change counts once they are made again.
    /// </summary>
    public static Func<Player, Skill, PvpEffect>? EffectOnPlayers { get; set; }

    /// <summary>
    /// Gets or sets whether an attackable that isn't a player takes the players' hits as a player
    /// would (the training dummies): the PvP defense, defense rate and <see cref="ForTarget"/>'s modifiers.
    /// </summary>
    public static Func<IAttackable, bool>? IsPvpTarget { get; set; }

    /// <summary>
    /// Gets or sets the modifiers of a hit of a player, their pet or their summoned monster on a
    /// target <see cref="IsPvpTarget"/> says yes to; as <see cref="For"/>.
    /// </summary>
    public static Func<Player, IAttackable, SkillEntry?, PvpHitSource, PvpHit>? ForTarget { get; set; }

    /// <summary>
    /// Raised when an attack on a player misses (the defender, the attacker, the hit without damage).
    /// A miss doesn't go through <see cref="PlugIns.IAttackableGotHitPlugIn"/>, which would start the
    /// self defense and pause the shield recovery: this is only for who counts hits and misses.
    /// </summary>
    public static event Action<Player, IAttacker, HitInfo>? Missed;

    /// <summary>
    /// Raises <see cref="Missed"/>.
    /// </summary>
    /// <param name="defender">The player the attack missed.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="hitInfo">The hit, without damage.</param>
    public static void OnMissed(Player defender, IAttacker attacker, HitInfo hitInfo) => Missed?.Invoke(defender, attacker, hitInfo);

    /// <summary>
    /// The power-ups of a buff skill scaled for one target, kept per original array and factor: the
    /// buffs are cast again every minute for hours, and each scaled element listens to its original.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Collections.Concurrent.ConcurrentDictionary<float, (AttributeDefinition Target, IElement BuffPowerUp)[]>> ScaledBuffs = new();

    /// <summary>
    /// Gets the power-ups of the caster's buff skill as the target gets them: <see cref="BuffScale"/>'s
    /// factor on each (<see cref="ScaledBuffElement"/>), or the same array without a hook or a factor.
    /// </summary>
    /// <param name="powerUps">The power-ups of the skill.</param>
    /// <param name="caster">The player who casts.</param>
    /// <param name="target">The target of the effect.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The power-ups to apply.</returns>
    public static (AttributeDefinition Target, IElement BuffPowerUp)[] ScaleBuff((AttributeDefinition Target, IElement BuffPowerUp)[] powerUps, Player caster, IAttackable target, Skill skill)
    {
        if (BuffScale is not { } buffScale || buffScale(caster, target, skill) is not (> 0 and var scale) || Math.Abs(scale - 1) < 0.0001f)
        {
            return powerUps;
        }

        return ScaledBuffs.GetOrCreateValue(powerUps).GetOrAdd(
            scale,
            factor => powerUps.Select(p => (p.Target, (IElement)new ScaledBuffElement(p.BuffPowerUp, factor, p.Target.MaximumValue))).ToArray());
    }
}

/// <summary>
/// Who hits the player.
/// </summary>
public enum PvpHitSource
{
    /// <summary>The player themself.</summary>
    Player,

    /// <summary>The player's pet (Dark Raven).</summary>
    Pet,

    /// <summary>A monster the player summoned.</summary>
    Summon,
}

/// <summary>
/// The modifiers of a hit between players; each 0 for the original.
/// </summary>
/// <param name="DamageMultiplier">Multiplies the final damage, after the combo and the double damage.</param>
/// <param name="HitChanceMultiplier">Multiplies the chance to hit (the result stays between 3 % and 100 %).</param>
/// <param name="ShieldShare">The share of the damage the defender's shield (SD) takes; OpenMU's is 0.9.</param>
/// <param name="ComboBonusMultiplier">Multiplies the combo bonus ((strength + agility + energy) / 2) a combo hit adds; 0 for the original.</param>
/// <param name="ArmorDecreaseCut">Taken off the defender's <see cref="Attributes.Stats.ArmorDamageDecrease"/> for this hit (0.1: ten points of percentage less); 0 for the original.</param>
/// <param name="NormalHit">The damage of a normal hit on this defender; with it, the final damage is squeezed towards it: normal x (damage / normal) ^ <paramref name="Squeeze"/>. 0 for the original.</param>
/// <param name="Squeeze">The exponent of the squeeze towards <paramref name="NormalHit"/>: 1 leaves the hit as it is, 0.5 halves the gap (four times the normal hit does twice), 0 makes every hit the normal one.</param>
public readonly record struct PvpHit(float DamageMultiplier, float HitChanceMultiplier, float ShieldShare, float ComboBonusMultiplier = 0, float ArmorDecreaseCut = 0, float NormalHit = 0, float Squeeze = 1);

/// <summary>
/// The modifiers of a skill's effect on players; each 0 for the original.
/// </summary>
/// <param name="DurationScale">Multiplies the duration of the effect on a player.</param>
/// <param name="ChanceScale">Multiplies the chance of the effect on a player.</param>
public readonly record struct PvpEffect(float DurationScale, float ChanceScale);

/// <summary>
/// An element whose value is another's times a constant; it keeps the other's aggregate type and
/// follows its changes.
/// </summary>
public sealed class ScaledElement : IElement
{
    private readonly IElement _inner;
    private readonly float _scale;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScaledElement"/> class.
    /// </summary>
    /// <param name="inner">The element to scale.</param>
    /// <param name="scale">The factor.</param>
    public ScaledElement(IElement inner, float scale)
    {
        this._inner = inner;
        this._scale = scale;
        inner.ValueChanged += (_, _) => this.ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public float Value => this._inner.Value * this._scale;

    /// <inheritdoc />
    public AggregateType AggregateType => this._inner.AggregateType;

    /// <inheritdoc />
    public override string ToString() => $"{this._inner} x {this._scale}";
}

/// <summary>
/// A buff's power-up times a factor, as it counts on its target. A multiplier keeps its neutral 1
/// and only its distance to it is scaled (x1.5 at 0.5 is x1.25; x1, a placeholder, stays x1). A
/// value past the maximum of its attribute is scaled from that maximum, or a capped buff (Soul
/// Barrier) would stay at its cap whatever the factor.
/// </summary>
public sealed class ScaledBuffElement : IElement
{
    private readonly IElement _inner;
    private readonly float _scale;
    private readonly float? _maximum;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScaledBuffElement"/> class.
    /// </summary>
    /// <param name="inner">The element to scale.</param>
    /// <param name="scale">The factor.</param>
    /// <param name="maximum">The maximum of the attribute the element adds to, if it has one.</param>
    public ScaledBuffElement(IElement inner, float scale, float? maximum)
    {
        this._inner = inner;
        this._scale = scale;
        this._maximum = maximum;
        inner.ValueChanged += (_, _) => this.ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public float Value
    {
        get
        {
            var value = this._inner.Value;
            if (this.AggregateType == AggregateType.Multiplicate)
            {
                return 1 + ((value - 1) * this._scale);
            }

            if (this._maximum is { } maximum && value > maximum)
            {
                value = maximum;
            }

            return value * this._scale;
        }
    }

    /// <inheritdoc />
    public AggregateType AggregateType => this._inner.AggregateType;

    /// <inheritdoc />
    public override string ToString() => $"{this._inner} x {this._scale}";
}
