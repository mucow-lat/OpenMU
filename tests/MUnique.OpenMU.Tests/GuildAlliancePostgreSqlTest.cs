// <copyright file="GuildAlliancePostgreSqlTest.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.Tests;

using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MUnique.OpenMU.GuildServer;
using MUnique.OpenMU.Interfaces;
using MUnique.OpenMU.Persistence.EntityFramework;
using Npgsql;
using GuildMemberRow = MUnique.OpenMU.Persistence.EntityFramework.Model.GuildMember;
using GuildServer = MUnique.OpenMU.GuildServer.GuildServer;

/// <summary>
/// Tests the membership changes of guilds which are in an alliance with a PostgreSQL database, because the
/// failures come from the change tracking of the guild contexts and never show with the in-memory persistence.
/// Set <c>OPENMU_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which
/// may create databases, to run it. It creates a database with a unique name and drops it afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class GuildAlliancePostgreSqlTest
{
    private const byte ServerId = 0;

    private readonly string _databaseName = "openmu_guild_alliance_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _contextProvider = null!;

    /// <summary>
    /// The guild whose member enters the game first after a restart; its context loads the alliance.
    /// </summary>
    public enum FirstLoaded
    {
        /// <summary>
        /// The guild server is not restarted, the guilds stay loaded as they were created.
        /// </summary>
        NoRestart,

        /// <summary>
        /// A member of the alliance master enters first.
        /// </summary>
        Master,

        /// <summary>
        /// A member of the allied guild enters first.
        /// </summary>
        Ally,
    }

    /// <summary>
    /// Creates the database with all migrations.
    /// </summary>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("OPENMU_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set OPENMU_TEST_POSTGRES to run the PostgreSQL tests of the guild alliances.");
        }

        // The migrations read the role names from 'User Id=...;' and their passwords from 'Password=...;'.
        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        // A guild member has the id of its character. The guild server never touches the characters,
        // so the tests go without accounts and characters and drop this one constraint instead.
        await using var context = new EntityDataContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            DO $$
            DECLARE constraint_name text;
            BEGIN
                FOR constraint_name IN
                    SELECT conname FROM pg_constraint
                    WHERE conrelid = 'guild."GuildMember"'::regclass AND confrelid = 'data."Character"'::regclass
                LOOP
                    EXECUTE 'ALTER TABLE guild."GuildMember" DROP CONSTRAINT ' || quote_ident(constraint_name);
                END LOOP;
            END $$;
            """).ConfigureAwait(false);
    }

    /// <summary>
    /// Drops the database and brings back the previous connection settings.
    /// </summary>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// Tests that an allied guild accepts a new member after a member left the alliance master.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task AllyAcceptsMemberAfterMemberLeftMasterAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Master, alliance.MasterMember).ConfigureAwait(false);

        var applicant = Player.Create();
        await alliance.JoinAsync(alliance.Ally, applicant).ConfigureAwait(false);

        await this.AssertNotMemberAsync(alliance.MasterMember).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Ally, applicant).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that the alliance master accepts a new member after a member left an allied guild.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task MasterAcceptsMemberAfterMemberLeftAllyAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Ally, alliance.AllyMember).ConfigureAwait(false);

        var applicant = Player.Create();
        await alliance.JoinAsync(alliance.Master, applicant).ConfigureAwait(false);

        await this.AssertNotMemberAsync(alliance.AllyMember).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Master, applicant).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that a member who left the alliance master can join an allied guild.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task MemberMovesFromMasterToAllyAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Master, alliance.MasterMember).ConfigureAwait(false);

        await alliance.JoinAsync(alliance.Ally, alliance.MasterMember).ConfigureAwait(false);

        await this.AssertMemberAsync(alliance, alliance.Ally, alliance.MasterMember).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that a member who left an allied guild can join the alliance master.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task MemberMovesFromAllyToMasterAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Ally, alliance.AllyMember).ConfigureAwait(false);

        await alliance.JoinAsync(alliance.Master, alliance.AllyMember).ConfigureAwait(false);

        await this.AssertMemberAsync(alliance, alliance.Master, alliance.AllyMember).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that the master of a disbanded allied guild can join the alliance master, and that the
    /// alliance master accepts other members afterwards as well.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task MasterAcceptsMembersOfDisbandedAllyAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);

        // A guild master who leaves disbands the guild.
        await alliance.LeaveAsync(alliance.Ally, alliance.AllyGuildMaster).ConfigureAwait(false);

        await alliance.JoinAsync(alliance.Master, alliance.AllyGuildMaster).ConfigureAwait(false);
        await alliance.JoinAsync(alliance.Master, alliance.AllyMember).ConfigureAwait(false);

        await this.AssertMemberAsync(alliance, alliance.Master, alliance.AllyGuildMaster).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Master, alliance.AllyMember).ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that a guild which keeps failing to save does not block the next applicants forever:
    /// several members leave the master, and the ally accepts two applicants in a row.
    /// </summary>
    /// <param name="firstLoaded">The guild which is loaded first.</param>
    [TestCase(FirstLoaded.NoRestart)]
    [TestCase(FirstLoaded.Master)]
    [TestCase(FirstLoaded.Ally)]
    public async Task AllyAcceptsSeveralMembersAfterMasterChangesAsync(FirstLoaded firstLoaded)
    {
        var alliance = await this.CreateAllianceAsync(firstLoaded).ConfigureAwait(false);
        var newcomer = Player.Create();
        await alliance.JoinAsync(alliance.Master, newcomer).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Master, alliance.MasterMember).ConfigureAwait(false);
        await alliance.LeaveAsync(alliance.Master, newcomer).ConfigureAwait(false);

        var first = Player.Create();
        var second = Player.Create();
        await alliance.JoinAsync(alliance.Ally, first).ConfigureAwait(false);
        await alliance.JoinAsync(alliance.Ally, first).ConfigureAwait(false);
        await alliance.JoinAsync(alliance.Ally, second).ConfigureAwait(false);

        await this.AssertMemberAsync(alliance, alliance.Ally, first).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Ally, second).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Master, alliance.MasterGuildMaster).ConfigureAwait(false);
    }

    private static string CreateGuildName(char prefix) => prefix + Guid.NewGuid().ToString("N")[..7];

    private GuildServer CreateGuildServer()
    {
        return new GuildServer(new Mock<IGuildChangePublisher>().Object, this._contextProvider, new TestOutputLogger());
    }

    /// <summary>
    /// Creates an alliance of two guilds, each with its guild master and one member, and loads it as wanted.
    /// </summary>
    private async ValueTask<Alliance> CreateAllianceAsync(FirstLoaded firstLoaded)
    {
        var alliance = new Alliance(this.CreateGuildServer(), CreateGuildName('M'), CreateGuildName('A'));
        var server = alliance.Server;
        Assert.That(await server.CreateGuildAsync(alliance.Master, alliance.MasterGuildMaster.Name, alliance.MasterGuildMaster.Id, new byte[32], ServerId).ConfigureAwait(false), Is.True);
        Assert.That(await server.CreateGuildAsync(alliance.Ally, alliance.AllyGuildMaster.Name, alliance.AllyGuildMaster.Id, new byte[32], ServerId).ConfigureAwait(false), Is.True);
        await alliance.JoinAsync(alliance.Master, alliance.MasterMember).ConfigureAwait(false);
        await alliance.JoinAsync(alliance.Ally, alliance.AllyMember).ConfigureAwait(false);
        var masterId = await server.GetGuildIdByNameAsync(alliance.Master).ConfigureAwait(false);
        var allyId = await server.GetGuildIdByNameAsync(alliance.Ally).ConfigureAwait(false);
        Assert.That(await server.CreateAllianceAsync(masterId, allyId).ConfigureAwait(false), Is.EqualTo(AllianceCreationResult.Success));
        await this.AssertMemberAsync(alliance, alliance.Master, alliance.MasterMember).ConfigureAwait(false);
        await this.AssertMemberAsync(alliance, alliance.Ally, alliance.AllyMember).ConfigureAwait(false);

        if (firstLoaded == FirstLoaded.NoRestart)
        {
            return alliance;
        }

        // A new guild server has nothing loaded, like after a restart. The guilds get loaded when their members enter.
        alliance.Server = this.CreateGuildServer();
        Player[] masterPlayers = [alliance.MasterGuildMaster, alliance.MasterMember];
        Player[] allyPlayers = [alliance.AllyGuildMaster, alliance.AllyMember];
        var players = firstLoaded == FirstLoaded.Master ? masterPlayers.Concat(allyPlayers) : allyPlayers.Concat(masterPlayers);
        foreach (var player in players)
        {
            await alliance.Server.PlayerEnteredGameAsync(player.Id, player.Name, ServerId).ConfigureAwait(false);
        }

        return alliance;
    }

    private async ValueTask AssertMemberAsync(Alliance alliance, string guildName, Player player)
    {
        var persistentGuildId = await alliance.Server.GetPersistentGuildIdByNameAsync(guildName).ConfigureAwait(false);
        Assert.That(persistentGuildId, Is.Not.Null, $"guild {guildName} exists");

        await using var context = new GuildContext();
        var row = await context.Set<GuildMemberRow>().AsNoTracking().SingleOrDefaultAsync(member => member.Id == player.Id).ConfigureAwait(false);
        Assert.That(row?.GuildId, Is.EqualTo(persistentGuildId), $"{player.Name} is saved as a member of {guildName}");

        var guildId = await alliance.Server.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
        var list = await alliance.Server.GetGuildListAsync(guildId).ConfigureAwait(false);
        Assert.That(list.Select(entry => entry.PlayerName), Does.Contain(player.Name), $"{player.Name} is in the member list of {guildName}");
    }

    private async ValueTask AssertNotMemberAsync(Player player)
    {
        await using var context = new GuildContext();
        var isMember = await context.Set<GuildMemberRow>().AsNoTracking().AnyAsync(member => member.Id == player.Id).ConfigureAwait(false);
        Assert.That(isMember, Is.False, $"{player.Name} is in no guild");
    }

    /// <summary>
    /// Writes the errors of the guild server to the test output: it catches them, so a failed test shows them there.
    /// </summary>
    private sealed class TestOutputLogger : ILogger<GuildServer>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel))
            {
                return;
            }

            var cause = exception?.GetBaseException();
            TestContext.Out.WriteLine($"[{logLevel}] {formatter(state, exception)} {cause?.GetType().Name}: {cause?.Message}");
        }
    }

    /// <summary>
    /// A character, of which the guild server knows the id and the name only.
    /// </summary>
    private sealed record Player(Guid Id, string Name)
    {
        public static Player Create()
        {
            var id = Guid.NewGuid();
            return new Player(id, "P" + id.ToString("N")[..9]);
        }
    }

    /// <summary>
    /// The guilds and members of a test.
    /// </summary>
    private sealed class Alliance(GuildServer server, string master, string ally)
    {
        public GuildServer Server { get; set; } = server;

        public string Master { get; } = master;

        public string Ally { get; } = ally;

        public Player MasterGuildMaster { get; } = Player.Create();

        public Player MasterMember { get; } = Player.Create();

        public Player AllyGuildMaster { get; } = Player.Create();

        public Player AllyMember { get; } = Player.Create();

        public async ValueTask JoinAsync(string guildName, Player player)
        {
            var guildId = await this.Server.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
            await this.Server.CreateGuildMemberAsync(guildId, player.Id, player.Name, GuildPosition.NormalMember, ServerId).ConfigureAwait(false);
        }

        public async ValueTask LeaveAsync(string guildName, Player player)
        {
            var guildId = await this.Server.GetGuildIdByNameAsync(guildName).ConfigureAwait(false);
            await this.Server.KickMemberAsync(guildId, player.Name).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gives every context the connection to the test database.
    /// </summary>
    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
