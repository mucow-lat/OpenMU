// <copyright file="PvmModifiers.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

using MUnique.OpenMU.DataModel.Entities;

/// <summary>
/// Modifiers of the fights against monsters (mu-cow), the counterpart of <see cref="PvpModifiers"/>:
/// a server can shape, per hit, what a player does to a monster and what a monster does to a player
/// without touching the fights between players. Both multiply the final damage of the original
/// formulas. Without a hook set, nothing changes.
/// </summary>
public static class PvmModifiers
{
    /// <summary>
    /// Gets or sets the factor of the damage of a player's hit (their own, their pet's or their
    /// summoned monster's) on a target which isn't a player; 0 or 1 for the original.
    /// </summary>
    public static Func<Player, IAttackable, SkillEntry?, float>? DamageDealt { get; set; }

    /// <summary>
    /// Gets or sets the factor of the damage of a monster's hit on a player; 0 or 1 for the original.
    /// </summary>
    public static Func<IAttacker, Player, float>? DamageTaken { get; set; }
}
