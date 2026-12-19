using WinControl.Core.Models;

namespace WinControl.Core.Interfaces;

/// <summary>Samples system load once per second while at least one subscriber is attached.</summary>
public interface IPerformanceMonitor
{
    /// <summary>Raised on a thread-pool thread after each sample.</summary>
    event EventHandler<PerformanceSample>? Sampled;

    PerformanceSample? Latest { get; }

    /// <summary>The last 120 samples, oldest first.</summary>
    IReadOnlyList<PerformanceSample> History { get; }

    /// <summary>Why GPU readings are unavailable, if they are.</summary>
    string? GpuUnavailableReason { get; }

    void Start();

    void Stop();
}
