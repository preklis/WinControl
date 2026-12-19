using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Core.Services;

/// <summary>
/// Central checks every management provider must run before applying a change.
/// Returns a reason to block, or null if the change may proceed (after user confirmation).
/// </summary>
public sealed class SafetyGuard(IAppSettings settings, IElevationService elevation)
{
    public string? Check(ComponentInfo component, OperationDescriptor operation, bool reducesFunctionality)
    {
        if (operation.IsReadOnly)
            return null;
        if (settings.ReadOnlyMode)
            return "Inspect-only mode is on. Turn it off in Settings to allow changes.";
        if (operation.Status != ImplementationStatus.Implemented)
            return $"The operation '{operation.Name}' is not implemented ({operation.Status}).";
        if (operation.RequiresElevation && !elevation.IsElevated)
            return "This operation requires administrator privileges. Restart WinControl as administrator.";
        if (reducesFunctionality && component.IsProtected)
            return $"'{component.Title}' is protected: {component.ProtectionReason ?? "critical Windows component"}.";
        return null;
    }

    /// <summary>Changes on anything above Low risk, or anything with dependents, require explicit confirmation.</summary>
    public static bool NeedsConfirmation(ComponentInfo component) =>
        component.Risk != RiskLevel.Low ||
        component.Dependencies.Any(d => d.Direction == DependencyDirection.RequiredBy);
}

/// <summary>In-memory settings. Inspect-only mode is off by default; users can turn it on to block all changes.</summary>
public sealed class AppSettings : IAppSettings
{
    private bool _readOnly;

    public bool ReadOnlyMode
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _readOnly = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;
}
