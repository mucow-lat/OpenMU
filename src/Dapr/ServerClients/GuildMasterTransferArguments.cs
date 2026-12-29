// <copyright file="GuildMasterTransferArguments.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.ServerClients;

/// <summary>
/// Arguments for handing a guild over to another of its members.
/// </summary>
public record GuildMasterTransferArguments(uint GuildId, string NewMasterName);
