// <copyright file="HitLimits.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

/// <summary>
/// Limits of a hit (mu-cow), next to <see cref="PvpModifiers"/> and <see cref="PvmModifiers"/>: the
/// most a chance or a share may reach whatever the gear adds up to, and how much of the reflected
/// damage goes back. They count in every fight, between players and against monsters. Without a
/// value set, nothing changes.
/// </summary>
public static class HitLimits
{
    /// <summary>Gets or sets the most the chance of a critical hit may be (0.5: half the hits); 0 for no limit.</summary>
    public static float CriticalChance { get; set; }

    /// <summary>Gets or sets the most the chance of an excellent hit may be; 0 for no limit.</summary>
    public static float ExcellentChance { get; set; }

    /// <summary>Gets or sets the most the chance of a double hit may be; 0 for no limit.</summary>
    public static float DoubleChance { get; set; }

    /// <summary>Gets or sets the most the gear's damage decrease (<see cref="Attributes.Stats.ArmorDamageDecrease"/>) may take off a hit; 0 for no limit.</summary>
    public static float ArmorDecrease { get; set; }

    /// <summary>Gets or sets the most a player may reflect of a hit (<see cref="Attributes.Stats.DamageReflection"/>); 0 for no limit.</summary>
    public static float Reflection { get; set; }

    /// <summary>Gets or sets the factor of the damage a player reflects to another player; 1 for the original, 0 for none.</summary>
    public static float ReflectionToPlayers { get; set; } = 1;

    /// <summary>Gets or sets the factor of the damage a player reflects to a monster; 1 for the original, 0 for none.</summary>
    public static float ReflectionToMonsters { get; set; } = 1;

    /// <summary>
    /// A value under its limit.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="limit">The limit; 0 for none.</param>
    /// <returns>The value, or the limit when it is over it.</returns>
    public static float Capped(float value, float limit) => limit > 0 && value > limit ? limit : value;
}
