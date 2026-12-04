// <copyright file="DeathPenalties.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic;

/// <summary>
/// The server's say on the penalties of a player's death (MuCow): whether a death loses experience
/// and money at all. Null keeps the plugins' own rules.
/// </summary>
public static class DeathPenalties
{
    /// <summary>
    /// Gets or sets whether a death is exempt from the experience and money losses: it receives the
    /// killed player and the killer, and returns <c>true</c> to keep both.
    /// </summary>
    public static Func<Player, IAttacker?, bool>? Exempt { get; set; }
}
