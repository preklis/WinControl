namespace WinControl.Core.Models;

/// <summary>
/// Observed state of a component. These flags are deliberately independent:
/// a component can be Installed but not Enabled, Enabled but not Running, etc.
/// Providers must only set flags they actually observed; never infer.
/// </summary>
[Flags]
public enum ComponentState
{
    None = 0,

    /// <summary>The provider found evidence that the component exists or is offered.</summary>
    Discovered = 1 << 0,

    /// <summary>Offered by Windows but not installed / not present (e.g. an optional feature that can be added).</summary>
    Available = 1 << 1,

    /// <summary>Present on this system.</summary>
    Installed = 1 << 2,

    /// <summary>Configured to be active (e.g. service start type is not Disabled, feature is turned on).</summary>
    Enabled = 1 << 3,

    /// <summary>Explicitly configured as disabled.</summary>
    Disabled = 1 << 4,

    /// <summary>Currently executing / active at runtime.</summary>
    Running = 1 << 5,

    /// <summary>Not currently executing.</summary>
    Stopped = 1 << 6,

    /// <summary>Runtime is paused or in a pending transition.</summary>
    Paused = 1 << 7,

    /// <summary>The provider could not determine the runtime state.</summary>
    StateUnknown = 1 << 8,
}

public static class ComponentStateExtensions
{
    public static IEnumerable<ComponentState> Flags(this ComponentState state) =>
        Enum.GetValues<ComponentState>().Where(f => f != ComponentState.None && state.HasFlag(f));

    public static string Describe(this ComponentState state) =>
        state == ComponentState.None ? "None" : string.Join(", ", state.Flags());
}
