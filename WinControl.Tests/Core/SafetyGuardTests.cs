using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Core.Services;

namespace WinControl.Tests.Core;

public class SafetyGuardTests
{
    private sealed class Elevation(bool elevated) : IElevationService { public bool IsElevated => elevated; }

    private static readonly OperationDescriptor Disable =
        new("disable", "Disable", "", ImplementationStatus.Implemented, RequiresElevation: true, MayRequireRestart: false, Reversible: true, "");

    private static ComponentInfo Component(bool isProtected) => new()
    {
        ModuleId = "m", Key = "k", Name = "k", IsProtected = isProtected, ProtectionReason = isProtected ? "core" : null,
    };

    [Fact]
    public void Inspect_only_mode_blocks_everything()
    {
        var guard = new SafetyGuard(new AppSettings { ReadOnlyMode = true }, new Elevation(true));
        Assert.Contains("Inspect-only", guard.Check(Component(false), Disable, reducesFunctionality: true));
    }

    [Fact]
    public void Changes_are_allowed_by_default()
    {
        Assert.False(new AppSettings().ReadOnlyMode);
    }

    [Fact]
    public void Protected_components_cannot_be_disabled()
    {
        var guard = new SafetyGuard(new AppSettings { ReadOnlyMode = false }, new Elevation(true));
        Assert.Contains("protected", guard.Check(Component(true), Disable, reducesFunctionality: true));
        Assert.Null(guard.Check(Component(true), Disable, reducesFunctionality: false));
    }

    [Fact]
    public void Elevation_is_required_when_declared()
    {
        var guard = new SafetyGuard(new AppSettings { ReadOnlyMode = false }, new Elevation(false));
        Assert.Contains("administrator", guard.Check(Component(false), Disable, reducesFunctionality: true));
    }

    [Fact]
    public void Planned_operations_are_refused()
    {
        var guard = new SafetyGuard(new AppSettings { ReadOnlyMode = false }, new Elevation(true));
        Assert.NotNull(guard.Check(Component(false), Disable with { Status = ImplementationStatus.Planned }, reducesFunctionality: false));
    }

    [Fact]
    public void Unassessed_risk_requires_confirmation()
    {
        Assert.True(SafetyGuard.NeedsConfirmation(Component(false)));
    }
}
