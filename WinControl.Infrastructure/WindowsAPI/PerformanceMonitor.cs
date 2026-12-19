using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>
/// Live system load. CPU, memory and kernel pools use Win32 calls (locale independent);
/// GPU uses the "GPU Engine" performance counters (Windows 10 1709+) the same way Task Manager does:
/// utilisation summed per engine across processes, then the busiest engine.
/// </summary>
public sealed partial class PerformanceMonitor(ILogger<PerformanceMonitor> logger) : IPerformanceMonitor, IDisposable
{
    private const int HistoryLength = 120;
    private readonly object _gate = new();
    private readonly LinkedList<PerformanceSample> _history = new();
    private readonly Dictionary<string, PerformanceCounter> _gpuCounters = new(StringComparer.Ordinal);
    private Timer? _timer;
    private long _prevIdle, _prevKernel, _prevUser;
    private DateTime _gpuInstancesRefreshed = DateTime.MinValue;
    private bool _gpuDisabled;
    private int _running;

    public event EventHandler<PerformanceSample>? Sampled;

    public PerformanceSample? Latest { get; private set; }

    public IReadOnlyList<PerformanceSample> History { get { lock (_gate) return _history.ToList(); } }

    public string? GpuUnavailableReason { get; private set; }

    public void Start()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        ReadCpuTimes(out _prevIdle, out _prevKernel, out _prevUser);
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _running, 0) == 0) return;
        _timer?.Dispose();
        _timer = null;
    }

    private void Tick()
    {
        try
        {
            var sample = Sample();
            lock (_gate)
            {
                _history.AddLast(sample);
                while (_history.Count > HistoryLength) _history.RemoveFirst();
            }
            Latest = sample;
            Sampled?.Invoke(this, sample);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Performance sample failed");
        }
    }

    internal PerformanceSample Sample()
    {
        double? cpu = null;
        if (ReadCpuTimes(out var idle, out var kernel, out var user))
        {
            var total = (kernel - _prevKernel) + (user - _prevUser); // kernel time includes idle time
            if (total > 0)
                cpu = Math.Clamp(100.0 * (total - (idle - _prevIdle)) / total, 0, 100);
            (_prevIdle, _prevKernel, _prevUser) = (idle, kernel, user);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);

        ulong? nonPaged = null, commit = null, commitLimit = null;
        var perf = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
        if (GetPerformanceInfo(ref perf, perf.cb))
        {
            var page = (ulong)perf.PageSize;
            nonPaged = (ulong)perf.KernelNonpaged * page;
            commit = (ulong)perf.CommitTotal * page;
            commitLimit = (ulong)perf.CommitLimit * page;
        }

        return new PerformanceSample(
            DateTimeOffset.Now,
            cpu,
            mem.ullTotalPhys - mem.ullAvailPhys,
            mem.ullTotalPhys,
            ReadGpu(),
            nonPaged,
            commit,
            commitLimit);
    }

    private double? ReadGpu()
    {
        if (_gpuDisabled) return null;
        try
        {
            if (DateTime.UtcNow - _gpuInstancesRefreshed > TimeSpan.FromSeconds(5))
                RefreshGpuInstances();

            var perEngine = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (instance, counter) in _gpuCounters)
            {
                float value;
                try { value = counter.NextValue(); }
                catch (InvalidOperationException) { continue; } // process exited since the last refresh
                var engine = EngineKey(instance);
                perEngine[engine] = perEngine.GetValueOrDefault(engine) + value;
            }
            return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _gpuDisabled = true;
            GpuUnavailableReason = "GPU counters are not available on this system.";
            logger.LogInformation(ex, "GPU counters unavailable");
            return null;
        }
    }

    private void RefreshGpuInstances()
    {
        _gpuInstancesRefreshed = DateTime.UtcNow;
        var category = new PerformanceCounterCategory("GPU Engine");
        var names = category.GetInstanceNames().ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _gpuCounters.Keys.Where(k => !names.Contains(k)).ToList())
        {
            _gpuCounters[gone].Dispose();
            _gpuCounters.Remove(gone);
        }
        foreach (var name in names.Where(n => !_gpuCounters.ContainsKey(n)))
        {
            var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, readOnly: true);
            counter.NextValue(); // prime: the first read of a rate counter is always 0
            _gpuCounters[name] = counter;
        }
    }

    /// <summary>"pid_1_luid_0x0_0xD1_phys_0_eng_3_engtype_3D" → "luid_0x0_0xD1_phys_0_eng_3_engtype_3D".</summary>
    internal static string EngineKey(string instance)
    {
        var i = instance.IndexOf("luid_", StringComparison.Ordinal);
        return i >= 0 ? instance[i..] : instance;
    }

    private static bool ReadCpuTimes(out long idle, out long kernel, out long user) => GetSystemTimes(out idle, out kernel, out user);

    public void Dispose()
    {
        Stop();
        foreach (var c in _gpuCounters.Values) c.Dispose();
        _gpuCounters.Clear();
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPerformanceInfo(ref PERFORMANCE_INFORMATION info, uint size);
}
