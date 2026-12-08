// <copyright file="PeriodicSaveProgressPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Saves the progress of players periodically when their status is 'EnteredWorld'.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PeriodicSaveProgressPlugIn_Name), Description = nameof(PlugInResources.PeriodicSaveProgressPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CEBBD5BD-B0DF-4768-816D-AF8DF78888B2")]
public class PeriodicSaveProgressPlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<PeriodicSaveProgressPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>
    /// The number of periodic saves in a row which persistence rejected for a player, after which the
    /// player is disconnected (MuWeb).
    /// </summary>
    /// <remarks>
    /// A rejected save (e.g. an item which is gone from the database, but still tracked as modified)
    /// keeps failing for the whole session: the stale entity stays in the context. Without this, the
    /// player keeps playing without anything being saved and loses all of it on logout. A new login
    /// loads the character from the database, so the loss is limited to a few minutes.
    /// </remarks>
    private const int MaxRejectedSavesInRow = 2;

    /// <summary>
    /// The number of players which are disconnected at most after one run. More of them at once point
    /// to a problem of the server or the database, not of single sessions: disconnecting everybody
    /// wouldn't help then, so it's only logged.
    /// </summary>
    private const int MaxDisconnectsPerRun = 3;

    private static readonly ConditionalWeakTable<Player, StrongBox<int>> RejectedSaves = new();

    private DateTime _nextRunUtc = DateTime.UtcNow;

    /// <inheritdoc />
    public PeriodicSaveProgressPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (DateTime.UtcNow < this._nextRunUtc)
        {
            return;
        }

        var configuration = this.Configuration ??= CreateDefaultConfiguration();
        this._nextRunUtc = DateTime.UtcNow + configuration.Interval;

        var logger = gameContext.LoggerFactory.CreateLogger(this.GetType().Name);
        using var scope = logger.BeginScope(gameContext);
        logger.LogDebug("Starting periodical save...");
        try
        {
            var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
            List<Player>? rejected = null;
            foreach (var player in players)
            {
                using var loggerScope = player.Logger.BeginScope(
                    ("Account", player.Account?.LoginName ?? string.Empty),
                    ("Character", player.SelectedCharacter?.Name ?? string.Empty));
                try
                {
                    if (player.PlayerState.CurrentState == PlayerState.EnteredWorld)
                    {
                        await player.SaveProgressAsync().ConfigureAwait(false);
                        RejectedSaves.Remove(player);
                    }
                    else
                    {
                        player.Logger.LogDebug("Skipping saving the progress periodically for player '{player}' because the state is {state}", player, player.PlayerState.CurrentState);
                    }
                }
                catch (Exception ex)
                {
                    player.Logger.LogError(ex, "Error when saving the progress periodically for player '{player}': {ex}", player, ex);
                    if (ex is PersistenceConflictException && CountRejectedSave(player))
                    {
                        (rejected ??= []).Add(player);
                    }
                }
            }

            logger.LogDebug("Finished periodical save without errors.");
            if (rejected is not null)
            {
                DisconnectRejected(rejected, logger);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error when saving player data periodically.");
        }
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        this._nextRunUtc = DateTime.UtcNow;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig()
    {
        return CreateDefaultConfiguration();
    }

    /// <summary>
    /// Counts a rejected save of the player.
    /// </summary>
    /// <returns><c>true</c>, if the player reached <see cref="MaxRejectedSavesInRow"/>.</returns>
    private static bool CountRejectedSave(Player player)
    {
        var count = RejectedSaves.GetOrCreateValue(player);
        count.Value++;
        return count.Value >= MaxRejectedSavesInRow;
    }

    private static void DisconnectRejected(List<Player> players, ILogger logger)
    {
        if (players.Count > MaxDisconnectsPerRun)
        {
            logger.LogError(
                "[SaveGuard] The saves of {Count} players were rejected {RejectedSaves} times in a row. Too many at once, so nobody is disconnected: check the database and the server.",
                players.Count,
                MaxRejectedSavesInRow);
            return;
        }

        foreach (var player in players)
        {
            RejectedSaves.Remove(player);

            // Never awaited: a disconnect which hangs must not stop the periodic saves of everybody else.
            _ = Task.Run(() => DisconnectAfterRejectedSavesAsync(player));
        }
    }

    private static async Task DisconnectAfterRejectedSavesAsync(Player player)
    {
        try
        {
            player.Logger.LogWarning(
                "[SaveGuard] {RejectedSaves} periodic saves in a row rejected for player {Player}, disconnecting it so that it loads again from the database.",
                MaxRejectedSavesInRow,
                player);
            try
            {
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(
                    "Hubo un problema al guardar tu personaje. Vuelve a entrar para seguir jugando.",
                    MessageType.GoldenCenter)).ConfigureAwait(false);

                // Gives the message a moment to reach the client before the connection closes.
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogDebug(ex, "Couldn't show the save problem message to player {Player}.", player);
            }

            await player.DisconnectAsync().ConfigureAwait(false);
            player.Logger.LogWarning("[SaveGuard] Disconnected player {Player}.", player);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "[SaveGuard] Couldn't disconnect player {Player}.", player);
        }
    }

    private static PeriodicSaveProgressPlugInConfiguration CreateDefaultConfiguration()
    {
        return new PeriodicSaveProgressPlugInConfiguration();
    }
}