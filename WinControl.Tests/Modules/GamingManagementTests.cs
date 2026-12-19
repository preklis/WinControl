using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;
using WinControl.Infrastructure.Backup;
using WinControl.Infrastructure.Database;
using WinControl.Modules.Gaming;

namespace WinControl.Tests.Modules;

/// <summary>Apply / verify / rollback / revert logic, using an in-memory setting (no system changes).</summary>
public sealed class GamingManagementTests : IAsyncLifetime
{
    private sealed class Elevation(bool elevated) : IElevationService { public bool IsElevated => elevated; }

    /// <summary>A fake setting stored in a field. "Sticky" fakes ignore writes to test rollback.</summary>
    private sealed class FakeTweak(string id = "fake", bool sticky = false, bool reduces = false) : PerformanceTweak
    {
        public string Value { get; set; } = "Off";
        public override string Id => id;
        public override string Name => "Fake";
        public override string Description => "d";
        public override string Effect => "e";
        public override string TradeOff => "t";
        public override string Target => "On";
        public override bool RequiresElevation => true;
        public override bool RequiresRestart => false;
        public override bool ReducesFunctionality => reduces;
        public override string Compatibility => "any";
        public override string Source => "memory";
        public override TweakReading Read() => new(Value, Value == "On", true, null, new Dictionary<string, string?> { ["v"] = Value });
        public override void ApplyTarget() { if (!sticky) Value = "On"; }
        public override void Restore(IReadOnlyDictionary<string, string?> s) => Value = s["v"]!;
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"wincontrol-gaming-{Guid.NewGuid():N}.db");
    private WinControlDatabase _db = null!;
    private SqliteBackupStore _backups = null!;
    private SqliteChangeHistoryStore _history = null!;

    public async Task InitializeAsync()
    {
        _db = new WinControlDatabase(_path);
        await _db.MigrateAsync();
        _backups = new SqliteBackupStore(_db);
        _history = new SqliteChangeHistoryStore(_db);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(f)) File.Delete(f);
        return Task.CompletedTask;
    }

    private GamingManagementProvider Provider(PerformanceTweak tweak, bool elevated = true, bool inspectOnly = false)
    {
        var elevation = new Elevation(elevated);
        return new GamingManagementProvider(
            new GamingTweaks([tweak]),
            new SafetyGuard(new AppSettings { ReadOnlyMode = inspectOnly }, elevation),
            new BackupService(_backups, _history, elevation),
            _backups,
            NullLogger<GamingManagementProvider>.Instance);
    }

    private static ComponentInfo Component(PerformanceTweak t) => GamingDiscoveryProvider.ToComponent(t, t.Read());

    [Fact]
    public async Task Apply_backs_up_changes_verifies_and_records()
    {
        var tweak = new FakeTweak();
        var p = Provider(tweak);

        var preview = await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.ApplyOperation), default);
        Assert.False(preview.IsBlocked);
        Assert.Equal("Off", preview.Changes.Single().CurrentValue);
        Assert.Equal("On", preview.Changes.Single().NewValue);

        var result = await p.ApplyAsync(preview, default);

        Assert.Equal(OperationOutcome.Succeeded, result.Outcome);
        Assert.Equal("On", tweak.Value);
        var backup = Assert.Single(await _backups.GetAllAsync());
        Assert.Equal(result.BackupId, backup.Id);
        Assert.Equal(OperationOutcome.Succeeded, Assert.Single(await _history.GetRecentAsync()).Outcome);
    }

    [Fact]
    public async Task Revert_restores_the_saved_value()
    {
        var tweak = new FakeTweak();
        var p = Provider(tweak);
        await p.ApplyAsync(await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.ApplyOperation), default), default);

        var revert = await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.RevertOperation), default);
        Assert.False(revert.IsBlocked);
        var result = await p.ApplyAsync(revert, default);

        Assert.Equal(OperationOutcome.Succeeded, result.Outcome);
        Assert.Equal("Off", tweak.Value);
        Assert.True(Assert.Single(await _backups.GetAllAsync()).Restored);
        Assert.Null(await p.LatestBackupAsync(tweak.Id)); // nothing left to revert
    }

    [Fact]
    public async Task A_change_that_does_not_take_is_rolled_back()
    {
        var tweak = new FakeTweak(sticky: true);
        var p = Provider(tweak);
        var result = await p.ApplyAsync(await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.ApplyOperation), default), default);
        Assert.Equal(OperationOutcome.RolledBack, result.Outcome);
        Assert.Equal("Off", tweak.Value);
    }

    [Fact]
    public async Task Already_at_target_is_blocked_and_recorded()
    {
        var tweak = new FakeTweak { Value = "On" };
        var p = Provider(tweak);
        var preview = await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.ApplyOperation), default);
        Assert.Contains("Already", preview.BlockedReason);
        Assert.Equal(OperationOutcome.Blocked, (await p.ApplyAsync(preview, default)).Outcome);
        Assert.Equal(OperationOutcome.Blocked, Assert.Single(await _history.GetRecentAsync()).Outcome);
    }

    [Theory]
    [InlineData(false, false, "administrator")]
    [InlineData(true, true, "Inspect-only")]
    public async Task Safety_guard_blocks(bool elevated, bool inspectOnly, string reason)
    {
        var tweak = new FakeTweak();
        var p = Provider(tweak, elevated, inspectOnly);
        var preview = await p.PreviewAsync(Component(tweak), new OperationRequest(GamingModule.ApplyOperation), default);
        Assert.Contains(reason, preview.BlockedReason);
        await p.ApplyAsync(preview, default);
        Assert.Equal("Off", tweak.Value);
    }

    [Fact]
    public async Task Revert_without_backup_is_blocked()
    {
        var tweak = new FakeTweak();
        var preview = await Provider(tweak).PreviewAsync(Component(tweak), new OperationRequest(GamingModule.RevertOperation), default);
        Assert.Contains("no saved value", preview.BlockedReason);
    }
}
