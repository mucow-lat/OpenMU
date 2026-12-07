// <copyright file="IItemDestroyedPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// A plugin interface which is called when an item got destroyed,
/// e.g. because it has been consumed, destroyed by the chaos machine or disappeared as item drop.
/// </summary>
[PlugInPoint("Item destroyed", "Is called when an item got destroyed, e.g. because it has been consumed or destroyed by the chaos machine or disappeared as item drop.")]
[Guid("C001640F-4630-45E2-9EA3-C574B62E7738")]
public interface IItemDestroyedPlugIn
{
    /// <summary>
    /// Is called when an item got destroyed, e.g. because it has been consumed or destroyed by the chaos machine
    /// or disappeared as item drop.
    /// </summary>
    /// <param name="item">The item.</param>
    void ItemDestroyed(Item item);

    /// <summary>
    /// Is called when an item got destroyed, with who had it and why: "expired" (on the floor),
    /// "mix-ok:Name" / "mix-fail:Name" (an ingredient of a chaos machine mix), or the file of the code
    /// which destroyed it from an inventory (e.g. "ItemConsumeAction").
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="player">The player who had it, if known.</param>
    /// <param name="reason">Why it was destroyed.</param>
    void ItemDestroyed(Item item, Player? player, string reason) => this.ItemDestroyed(item);
}