using System.ServiceProcess;
using WinControl.Core.Models;
using WinControl.Modules.Services;

namespace WinControl.Tests.Modules;

/// <summary>Unit tests for mapping raw service configuration to components (no system access).</summary>
public class ServiceComponentTests
{
    private static readonly HashSet<string> Existing = new(StringComparer.OrdinalIgnoreCase) { "RpcSs" };

    private static ComponentInfo Build(ServiceRecord r, ServiceControllerStatus? status = ServiceControllerStatus.Stopped, params string[] requiredBy) =>
        ServiceDiscoveryProvider.BuildComponent(r, status, 0, requiredBy, Existing, s => s);

    [Fact]
    public void Disabled_stopped_service_has_independent_flags()
    {
        var c = Build(new ServiceRecord { Name = "Foo", Type = 0x10, Start = 4, ErrorControl = 1 });
        Assert.True(c.State.HasFlag(ComponentState.Installed));
        Assert.True(c.State.HasFlag(ComponentState.Disabled));
        Assert.True(c.State.HasFlag(ComponentState.Stopped));
        Assert.False(c.State.HasFlag(ComponentState.Enabled));
        Assert.False(c.State.HasFlag(ComponentState.Running));
    }

    [Fact]
    public void No_dependents_is_not_assessed_rather_than_safe()
    {
        var c = Build(new ServiceRecord { Name = "Foo", Type = 0x10, Start = 3, ErrorControl = 1 });
        Assert.False(c.IsProtected);
        Assert.Equal(RiskLevel.NotAssessed, c.Risk);
    }

    [Theory]
    [InlineData(3, null, 3)]   // ErrorControl Critical
    [InlineData(1, 1, 3)]      // LaunchProtected
    [InlineData(1, null, 0)]   // Boot-start
    public void Evidence_based_protection(int errorControl, int? launchProtected, int start)
    {
        var c = Build(new ServiceRecord { Name = "Foo", Type = 0x1, Start = start, ErrorControl = errorControl, LaunchProtected = launchProtected });
        Assert.True(c.IsProtected);
        Assert.Equal(RiskLevel.Critical, c.Risk);
    }

    [Fact]
    public void Dependencies_in_both_directions()
    {
        var c = Build(new ServiceRecord { Name = "Foo", Type = 0x20, Start = 2, ErrorControl = 1, DependOnService = ["RpcSs", "Missing"] },
            ServiceControllerStatus.Running, "A", "B", "C");

        Assert.Equal(RiskLevel.High, c.Risk);
        Assert.Contains(c.Dependencies, d => d is { Direction: DependencyDirection.DependsOn, TargetKey: "RpcSs", TargetExists: true });
        Assert.Contains(c.Dependencies, d => d is { Direction: DependencyDirection.DependsOn, TargetKey: "Missing", TargetExists: false });
        Assert.Equal(3, c.Dependencies.Count(d => d.Direction == DependencyDirection.RequiredBy));
    }

    [Theory]
    [InlineData(0x1, "Kernel driver")]
    [InlineData(0x2, "File system driver")]
    [InlineData(0x10, "Service (own process)")]
    [InlineData(0x20, "Service (shared process)")]
    [InlineData(0x60, "Per-user service template")]
    [InlineData(0xE0, "Per-user service instance")]
    public void Categories(int type, string expected) => Assert.Equal(expected, ServiceConstants.Category(type));

    [Fact]
    public void Delayed_and_trigger_start_are_described()
    {
        Assert.Equal("Automatic (Delayed Start) (Trigger Start)", ServiceConstants.StartType(2, delayed: true, triggers: true));
        Assert.Equal("Boot", ServiceConstants.StartType(0, delayed: false, triggers: true));
    }
}
