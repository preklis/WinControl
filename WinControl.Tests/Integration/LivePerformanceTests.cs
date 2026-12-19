using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;
using WinControl.Infrastructure.Backup;
using WinControl.Infrastructure.Database;
using WinControl.Infrastructure.WindowsAPI;
using WinControl.Modules.Gaming;
using WinControl.Modules.Services;

namespace WinControl.Tests.Integration;

/// <summary>Reads and previews only: these tests never change the machine they run on.</summary>
[Trait("Category", "Integration")]
public class LivePerformanceTests
{
    private sealed class Elevated : IElevationService { public bool IsElevated => true; }

    [Fact]
    public void Performance_monitor_reads_real_values()
    {
        using var monitor = new PerformanceMonitor(NullLogger<PerformanceMonitor>.Instance);
        monitor.Sample();
        Thread.Sleep(1100);
        var s = monitor.Sample();

        Assert.NotNull(s.CpuPercent);
        Assert.InRange(s.CpuPercent!.Value, 0, 100);
        Assert.True(s.MemoryTotalBytes > 0);
        Assert.InRange(s.MemoryUsedBytes, 1UL, s.MemoryTotalBytes);
        Assert.True(s.NonPagedPoolBytes > 0);
        Assert.True(s.CommitLimitBytes >= s.CommitBytes);
        if (s.GpuPercent is { } gpu) Assert.InRange(gpu, 0, 100);
    }

    [Fact]
    public void Gpu_engine_key_strips_the_process()
    {
        Assert.Equal("luid_0x0_0xD1_phys_0_eng_3_engtype_3D",
            PerformanceMonitor.EngineKey("pid_1234_luid_0x0_0xD1_phys_0_eng_3_engtype_3D"));
    }

    [Fact]
    public async Task Every_gaming_setting_can_be_read()
    {
        var tweaks = new GamingTweaks();
        var result = await new GamingDiscoveryProvider(tweaks, NullLogger<GamingDiscoveryProvider>.Instance)
            .DiscoverAsync(new DiscoveryContext(new SystemProfile()), default);

        Assert.Empty(result.Warnings);
        Assert.Equal(tweaks.All.Count, result.Components.Count);
        Assert.All(result.Components, c => Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("Current"))));

        // Ndu exists on Windows 10 and 11 and is a kernel driver whose start type we can read.
        var ndu = new NduTweak().Read();
        Assert.True(ndu.Available);
        Assert.NotNull(ndu.Snapshot["start"]);
    }

    [Fact]
    public async Task Service_previews_enforce_protection_without_changing_anything()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wincontrol-svc-{Guid.NewGuid():N}.db");
        var db = new WinControlDatabase(path);
        await db.MigrateAsync();
        try
        {
            var store = new SqliteBackupStore(db);
            var p = new ServiceManagementProvider(
                new SafetyGuard(new AppSettings(), new Elevated()),
                new BackupService(store, new SqliteChangeHistoryStore(db), new Elevated()),
                store, NullLogger<ServiceManagementProvider>.Instance);

            var services = (await new ServiceDiscoveryProvider(NullLogger<ServiceDiscoveryProvider>.Instance)
                .DiscoverAsync(new DiscoveryContext(new SystemProfile()), default)).Components.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);

            var stopRpc = await p.PreviewAsync(services["RpcSs"], new OperationRequest("stop"), default);
            Assert.Contains("protected", stopRpc.BlockedReason);

            var disableRpc = await p.PreviewAsync(services["RpcSs"], new OperationRequest("set-start-type",
                new Dictionary<string, string> { [ServiceManagementProvider.ModeArgument] = "Disabled" }), default);
            Assert.NotNull(disableRpc.BlockedReason);

            var bootDriver = services.Values.First(c => c.GetProperty("Start (raw)") == "0");
            Assert.Contains("Boot and System", (await p.PreviewAsync(bootDriver, new OperationRequest("set-start-type",
                new Dictionary<string, string> { [ServiceManagementProvider.ModeArgument] = "Manual" }), default)).BlockedReason);

            // Ndu is not protected: disabling it is allowed (it may already be disabled on this PC).
            var ndu = await p.PreviewAsync(services["Ndu"], new OperationRequest("set-start-type",
                new Dictionary<string, string> { [ServiceManagementProvider.ModeArgument] = "Disabled" }), default);
            Assert.True(ndu.BlockedReason is null || ndu.BlockedReason.StartsWith("Already", StringComparison.Ordinal), ndu.BlockedReason);
            Assert.True(ndu.RequiresRestart);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { path, path + "-wal", path + "-shm" }) if (File.Exists(f)) File.Delete(f);
        }
    }
}
