using Microsoft.Extensions.Logging.Abstractions;
using WinControl.Core.Discovery;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;

namespace WinControl.Tests.Core;

public class DiscoveryEngineTests
{
    private sealed class FakeProfile : ISystemProfileProvider
    {
        public Task<SystemProfile> GetProfileAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SystemProfile { Build = 22631 });
    }

    private sealed class MemorySnapshots : IScanSnapshotStore
    {
        public List<ModuleDiscoveryResult> Saved { get; } = [];
        public Task<long> SaveAsync(ModuleDiscoveryResult result, CancellationToken cancellationToken = default) { Saved.Add(result); return Task.FromResult((long)Saved.Count); }
        public Task<IReadOnlyDictionary<string, ComponentState>?> GetLatestStatesAsync(string moduleId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, ComponentState>?>(null);
        public Task<IReadOnlyList<ModuleScanState>> GetLastScansAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModuleScanState>>([]);
    }

    private sealed class FakeModule(string id, Func<ModuleDiscoveryResult> discover) : IManagementModule, IDiscoveryProvider
    {
        public ModuleDescriptor Descriptor { get; } = new(id, id, "Test", "", "", [], [], "");
        public IDiscoveryProvider Discovery => this;
        public IManagementProvider? Management => null;
        public Task<ModuleDiscoveryResult> DiscoverAsync(DiscoveryContext context, CancellationToken cancellationToken) => Task.FromResult(discover());
    }

    private static ModuleDiscoveryResult Ok(string id, int n, params string[] warnings) => new()
    {
        ModuleId = id,
        Components = Enumerable.Range(0, n).Select(i => new ComponentInfo { ModuleId = id, Key = $"k{i}", Name = $"n{i}" }).ToList(),
        Warnings = warnings,
    };

    [Fact]
    public async Task A_failing_module_does_not_affect_others()
    {
        var catalog = new ComponentCatalog();
        var snapshots = new MemorySnapshots();
        var engine = new DiscoveryEngine(
            [new FakeModule("good", () => Ok("good", 3)), new FakeModule("bad", () => throw new InvalidOperationException("boom"))],
            new FakeProfile(), catalog, snapshots, NullLogger<DiscoveryEngine>.Instance);

        await engine.ScanAllAsync();

        var states = engine.States.ToDictionary(s => s.ModuleId);
        Assert.Equal(ScanStatus.Completed, states["good"].Status);
        Assert.Equal(3, states["good"].ComponentCount);
        Assert.Equal(ScanStatus.Failed, states["bad"].Status);
        Assert.Equal("boom", states["bad"].Message);
        Assert.Equal(3, catalog.TotalCount);
        Assert.Single(snapshots.Saved);
    }

    [Fact]
    public async Task Warnings_are_reported_in_status()
    {
        var engine = new DiscoveryEngine(
            [new FakeModule("w", () => Ok("w", 1, "partial"))],
            new FakeProfile(), new ComponentCatalog(), new MemorySnapshots(), NullLogger<DiscoveryEngine>.Instance);

        await engine.ScanModuleAsync("w");

        Assert.Equal(ScanStatus.CompletedWithWarnings, engine.States.Single().Status);
    }

    [Fact]
    public void Duplicate_module_ids_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => new DiscoveryEngine(
            [new FakeModule("x", () => Ok("x", 0)), new FakeModule("X", () => Ok("X", 0))],
            new FakeProfile(), new ComponentCatalog(), new MemorySnapshots(), NullLogger<DiscoveryEngine>.Instance));
    }
}
