using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.App.ViewModels;

/// <summary>One live reading: a sparkline over the last minute above the exact current value.</summary>
public sealed partial class MetricViewModel(string label, string detail) : ObservableObject
{
    public const double Width = 160, Height = 34;

    public string Label { get; } = label;

    /// <summary>What the number means, shown as a tooltip.</summary>
    public string Detail { get; } = detail;

    [ObservableProperty]
    private string _value = "—";

    [ObservableProperty]
    private string _unit = string.Empty;

    [ObservableProperty]
    private string? _subValue;

    [ObservableProperty]
    private PointCollection _points = [];

    [ObservableProperty]
    private bool _available = true;

    /// <summary>Plots values; percentages use a fixed 0–100 scale, everything else its own min–max.</summary>
    public void Plot(IReadOnlyList<double?> values, bool percent)
    {
        var known = values.Where(v => v.HasValue).Select(v => v!.Value).ToList();
        var pts = new PointCollection();
        if (known.Count > 1)
        {
            double lo = percent ? 0 : known.Min(), hi = percent ? 100 : known.Max();
            if (!percent && hi - lo < 1e-9) { lo -= 1; hi += 1; }
            var step = Width / Math.Max(1, values.Count - 1);
            for (var i = 0; i < values.Count; i++)
                if (values[i] is { } v)
                    pts.Add(new Point(i * step, Height - 2 - (Math.Clamp((v - lo) / (hi - lo), 0, 1) * (Height - 4))));
        }
        pts.Freeze();
        Points = pts;
    }
}

public sealed class TelemetryViewModel : ObservableObject
{
    private const int Window = 60;
    private readonly IPerformanceMonitor _monitor;

    public TelemetryViewModel(IPerformanceMonitor monitor)
    {
        _monitor = monitor;
        monitor.Sampled += (_, _) => Ui.Run(Update);
        monitor.Start();
        Update();
    }

    public MetricViewModel Cpu { get; } = new("CPU", "Total processor use, as in Task Manager.");
    public MetricViewModel Memory { get; } = new("Memory", "Physical memory in use.");
    public MetricViewModel Gpu { get; } = new("GPU", "Busiest GPU engine, as in Task Manager.");
    public MetricViewModel NonPagedPool { get; } = new("Non-paged pool", "Kernel memory that can't be paged out. Drivers such as Ndu allocate from it; steady growth over hours is worth investigating.");

    public IReadOnlyList<MetricViewModel> All => [Cpu, Memory, Gpu, NonPagedPool];

    private void Update()
    {
        var history = _monitor.History.TakeLast(Window).ToList();
        if (_monitor.Latest is not { } s) return;

        Cpu.Value = s.CpuPercent is { } c ? c.ToString("0") : "—";
        Cpu.Unit = "%";
        Cpu.Plot(history.Select(h => h.CpuPercent).ToList(), percent: true);

        Memory.Value = s.MemoryPercent.ToString("0");
        Memory.Unit = "%";
        Memory.SubValue = $"{Gb(s.MemoryUsedBytes)} of {Gb(s.MemoryTotalBytes)} GB";
        Memory.Plot(history.Select(h => (double?)h.MemoryPercent).ToList(), percent: true);

        Gpu.Available = s.GpuPercent is not null;
        Gpu.Value = s.GpuPercent is { } g ? g.ToString("0") : "—";
        Gpu.Unit = s.GpuPercent is null ? string.Empty : "%";
        Gpu.SubValue = s.GpuPercent is null ? _monitor.GpuUnavailableReason ?? "Not available" : null;
        Gpu.Plot(history.Select(h => h.GpuPercent).ToList(), percent: true);

        NonPagedPool.Value = s.NonPagedPoolBytes is { } np ? (np / 1048576.0).ToString("0") : "—";
        NonPagedPool.Unit = "MB";
        if (history.Count > 1 && history[0].NonPagedPoolBytes is { } first && s.NonPagedPoolBytes is { } now)
        {
            var delta = ((long)now - (long)first) / 1048576.0;
            var secs = (s.Timestamp - history[0].Timestamp).TotalSeconds;
            NonPagedPool.SubValue = $"{(delta >= 0 ? "+" : "")}{delta:0.0} MB in the last {secs:0} s";
        }
        NonPagedPool.Plot(history.Select(h => h.NonPagedPoolBytes is { } b ? (double?)b : null).ToList(), percent: false);
    }

    private static string Gb(ulong bytes) => (bytes / 1073741824.0).ToString("0.0");
}
