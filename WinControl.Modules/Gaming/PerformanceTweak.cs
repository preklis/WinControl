namespace WinControl.Modules.Gaming;

/// <summary>The observed state of a tweak. Snapshot holds exactly what is needed to restore it.</summary>
public sealed record TweakReading(
    string Current,
    bool AtTarget,
    bool Available,
    string? UnavailableReason,
    IReadOnlyDictionary<string, string?> Snapshot);

/// <summary>
/// One documented, reversible system setting that affects game performance.
/// Implementations must only read in <see cref="Read"/> and must restore exactly what Read captured.
/// </summary>
public abstract class PerformanceTweak
{
    public abstract string Id { get; }
    public abstract string Name { get; }

    /// <summary>What the setting is.</summary>
    public abstract string Description { get; }

    /// <summary>What changing it to the game profile does.</summary>
    public abstract string Effect { get; }

    /// <summary>What you give up.</summary>
    public abstract string TradeOff { get; }

    /// <summary>The game-profile value, as shown to the user.</summary>
    public abstract string Target { get; }

    public abstract bool RequiresElevation { get; }
    public abstract bool RequiresRestart { get; }
    public abstract string Compatibility { get; }

    /// <summary>True when the game profile turns a Windows feature off.</summary>
    public virtual bool ReducesFunctionality => false;

    /// <summary>Where the value lives, shown in the details.</summary>
    public abstract string Source { get; }

    /// <summary>A related component in another module (e.g. the Ndu service).</summary>
    public virtual (string ModuleId, string Key)? Related => null;

    public abstract TweakReading Read();

    public abstract void ApplyTarget();

    public abstract void Restore(IReadOnlyDictionary<string, string?> snapshot);

    protected static int WindowsBuild => Environment.OSVersion.Version.Build;

    protected static TweakReading Unavailable(string reason) =>
        new("Not available", AtTarget: false, Available: false, reason, new Dictionary<string, string?>());
}
