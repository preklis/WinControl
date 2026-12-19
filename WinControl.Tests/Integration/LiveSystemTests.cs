using Microsoft.Extensions.Logging.Abstractions;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Infrastructure.WindowsAPI;
using WinControl.Modules.Services;

namespace WinControl.Tests.Integration;

/// <summary>
/// Integration tests against the real machine (read-only). They verify that discovery returns
/// genuine Windows data. Run with: dotnet test --filter Category=Integration
/// </summary>
[Trait("Category", "Integration")]
public class LiveSystemTests
{
    private static async Task<SystemProfile> Profile() =>
        await new SystemProfileProvider(new ElevationService(), NullLogger<SystemProfileProvider>.Instance).GetProfileAsync();

    [Fact]
    public async Task System_profile_detects_windows_10_or_11()
    {
        var p = await Profile();
        Assert.True(p.Build >= 10240, $"build {p.Build}");
        Assert.Equal(p.Build >= 22000 ? "Windows 11" : "Windows 10", p.OsFamily);
        Assert.False(string.IsNullOrWhiteSpace(p.EditionId));
        Assert.False(string.IsNullOrWhiteSpace(p.Processor));
        Assert.True(p.LogicalProcessors > 0);
        Assert.True(p.TotalMemoryBytes > 0);
        Assert.NotEqual("Unknown", p.FirmwareType);
        Assert.Empty(p.Warnings);
    }

    [Fact]
    public async Task Services_discovery_returns_real_services_and_drivers()
    {
        var provider = new ServiceDiscoveryProvider(NullLogger<ServiceDiscoveryProvider>.Instance);
        var result = await provider.DiscoverAsync(new DiscoveryContext(await Profile()), CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.Components.Count > 200, $"only {result.Components.Count} services");

        var byKey = result.Components.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);

        // RPC is always running, always protected, and many services depend on it.
        var rpc = byKey["RpcSs"];
        Assert.True(rpc.State.HasFlag(ComponentState.Running));
        Assert.True(rpc.IsProtected);
        Assert.Contains(rpc.Dependencies, d => d.Direction == DependencyDirection.RequiredBy);
        Assert.False(string.IsNullOrWhiteSpace(rpc.DisplayName));
        Assert.DoesNotContain("@", rpc.DisplayName![..1]);

        // Ndu (Network Data Usage) is a kernel driver service on Windows 10 and 11.
        var ndu = byKey["Ndu"];
        Assert.Equal("Kernel driver", ndu.Category);

        // Both runtime states and both config states must actually occur.
        Assert.Contains(result.Components, c => c.State.HasFlag(ComponentState.Stopped));
        Assert.Contains(result.Components, c => c.State.HasFlag(ComponentState.Disabled));

        // Indirect strings were resolved for the vast majority of display names.
        var unresolved = result.Components.Count(c => c.DisplayName?.StartsWith('@') == true);
        Assert.Equal(0, unresolved);
    }
}
