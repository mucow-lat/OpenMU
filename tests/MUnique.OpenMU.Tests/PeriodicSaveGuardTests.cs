// <copyright file="PeriodicSaveGuardTests.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using MUnique.OpenMU.DataModel.Configuration;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.PlugIns;
using MUnique.OpenMU.Persistence;
using MUnique.OpenMU.Persistence.InMemory;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// Tests for the guard of the <see cref="PeriodicSaveProgressPlugIn"/>, which disconnects a player whose
/// saves are rejected by the persistence again and again, so that it doesn't keep playing unsaved.
/// </summary>
[TestFixture]
public class PeriodicSaveGuardTests
{
    /// <summary>
    /// Verifies that a player whose periodic save is rejected twice in a row is disconnected, and not
    /// after the first rejection.
    /// </summary>
    [Test]
    public async ValueTask PlayerIsDisconnectedAfterTwoRejectedSavesAsync()
    {
        var (gameContext, saves) = CreateGameContext();
        var player = await AddPlayerAsync(gameContext).ConfigureAwait(false);
        var plugIn = new PeriodicSaveProgressPlugIn();
        saves.Reject = true;

        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));

        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        Assert.That(await WaitForAsync(() => IsGone(player)).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// Verifies that a successful save between two rejected ones starts the count again.
    /// </summary>
    [Test]
    public async ValueTask SuccessfulSaveResetsTheCountAsync()
    {
        var (gameContext, saves) = CreateGameContext();
        var player = await AddPlayerAsync(gameContext).ConfigureAwait(false);
        var plugIn = new PeriodicSaveProgressPlugIn();

        saves.Reject = true;
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        saves.Reject = false;
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        saves.Reject = true;
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);

        await Task.Delay(3000).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// Verifies that nobody is disconnected when the saves of many players are rejected at once, which
    /// points to a problem of the server instead of single sessions.
    /// </summary>
    [Test]
    public async ValueTask NobodyIsDisconnectedWhenManySavesAreRejectedAsync()
    {
        var (gameContext, saves) = CreateGameContext();
        var players = new List<Player>();
        for (var i = 0; i < 4; i++)
        {
            players.Add(await AddPlayerAsync(gameContext).ConfigureAwait(false));
        }

        var plugIn = new PeriodicSaveProgressPlugIn();
        saves.Reject = true;
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);

        await Task.Delay(3000).ConfigureAwait(false);
        Assert.That(players.Select(p => p.PlayerState.CurrentState), Is.All.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// Verifies that an error which isn't a rejection of the persistence (e.g. a lost connection to the
    /// database) never disconnects the player.
    /// </summary>
    [Test]
    public async ValueTask OtherSaveErrorsDoNotDisconnectAsync()
    {
        var (gameContext, saves) = CreateGameContext();
        var player = await AddPlayerAsync(gameContext).ConfigureAwait(false);
        var plugIn = new PeriodicSaveProgressPlugIn();
        saves.Fail = true;

        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);
        await RunAsync(plugIn, gameContext).ConfigureAwait(false);

        await Task.Delay(3000).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private static bool IsGone(Player player)
    {
        var state = player.PlayerState.CurrentState;
        return state == PlayerState.Disconnected || state == PlayerState.Finished;
    }

    private static async ValueTask<bool> WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
        }

        return condition();
    }

    private static async ValueTask RunAsync(PeriodicSaveProgressPlugIn plugIn, GameContext gameContext)
    {
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
    }

    private static async ValueTask<Player> AddPlayerAsync(GameContext gameContext)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private static (GameContext GameContext, SaveSwitch Saves) CreateGameContext()
    {
        var saves = new SaveSwitch();
        var provider = DispatchProxy.Create<IPersistenceContextProvider, ProviderProxy>();
        ((ProviderProxy)(object)provider).Init(new InMemoryPersistenceContextProvider(), saves);

        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return (gameContext, saves);
    }

    private sealed class SaveSwitch
    {
        public volatile bool Reject;

        public volatile bool Fail;
    }

    /// <summary>
    /// Wraps the in-memory provider, so that the contexts of players can reject their saves.
    /// </summary>
    private class ProviderProxy : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private SaveSwitch _saves = null!;

        public void Init(IPersistenceContextProvider inner, SaveSwitch saves)
        {
            this._inner = inner;
            this._saves = saves;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerContext)
            {
                var proxy = DispatchProxy.Create<IPlayerContext, PlayerContextProxy>();
                ((PlayerContextProxy)(object)proxy).Init(playerContext, this._saves);
                return proxy;
            }

            return result;
        }
    }

    private class PlayerContextProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private SaveSwitch _saves = null!;

        public void Init(IPlayerContext inner, SaveSwitch saves)
        {
            this._inner = inner;
            this._saves = saves;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SaveChangesAsync))
            {
                if (this._saves.Reject)
                {
                    throw new PersistenceConflictException(new InvalidOperationException("Rejected by the test."));
                }

                if (this._saves.Fail)
                {
                    throw new TimeoutException("Database not reachable in the test.");
                }
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }
}
