namespace WinControl.Core.Models;

/// <summary>One reading of system load. Null means "not available on this system", never zero.</summary>
public sealed record PerformanceSample(
    DateTimeOffset Timestamp,
    double? CpuPercent,
    ulong MemoryUsedBytes,
    ulong MemoryTotalBytes,
    double? GpuPercent,
    ulong? NonPagedPoolBytes,
    ulong? CommitBytes,
    ulong? CommitLimitBytes)
{
    public double MemoryPercent => MemoryTotalBytes == 0 ? 0 : 100.0 * MemoryUsedBytes / MemoryTotalBytes;
}
