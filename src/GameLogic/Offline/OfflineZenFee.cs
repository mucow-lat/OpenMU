// <copyright file="OfflineZenFee.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.Offline;

/// <summary>
/// Lets a plugin exempt some offline players from the MU Helper's periodic Zen fee
/// (<see cref="ZenConsumptionHandler"/>), e.g. a perk of the account.
/// </summary>
public static class OfflineZenFee
{
    /// <summary>
    /// Gets or sets the check which tells if the offline player pays no fee; null for none.
    /// </summary>
    public static Func<Player, bool>? IsFree { get; set; }
}
