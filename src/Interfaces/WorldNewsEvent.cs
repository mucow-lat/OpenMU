// <copyright file="WorldNewsEvent.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Interfaces;

/// <summary>
/// A piece of world news written by a plugin of the server (a reset milestone, a big upgrade, a jackpot, a boss),
/// told as it comes: the sender writes the title and the text, Discord markdown already escaped.
/// </summary>
/// <param name="ServerId">The identifier of the game server on which the event happened.</param>
/// <param name="TimestampUtc">The timestamp, in UTC, when the event happened.</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The text, with Discord markdown.</param>
/// <param name="Color">The color of the message (0xRRGGBB); null for the milestones' color.</param>
public sealed record WorldNewsEvent(byte ServerId, DateTime TimestampUtc, string Title, string Description, int? Color = null)
    : GameEvent(ServerId, TimestampUtc);
