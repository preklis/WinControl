using System.Globalization;
using Microsoft.Win32;
using WinControl.Infrastructure.WindowsAPI;

namespace WinControl.Modules.Gaming;

/// <summary>Switches to the High performance (or Ultimate Performance) power plan.</summary>
public sealed class PowerPlanTweak : PerformanceTweak
{
    public override string Id => "power-plan";
    public override string Name => "Power plan";
    public override string Description => "The Windows power plan decides how quickly the processor scales its clock speed up and down.";
    public override string Effect => "Keeps the processor ready at higher clock speeds instead of scaling down between bursts of load, which can smooth out frame-time spikes.";
    public override string TradeOff => "More power draw and heat. On laptops, shorter battery life.";
    public override string Target => "High (or Ultimate) performance";
    public override bool RequiresElevation => false;
    public override bool RequiresRestart => false;
    public override string Compatibility => "Windows 10 and 11. Not offered on PCs that only expose Balanced (Modern Standby).";
    public override string Source => "Power plans (powrprof API)";

    /// <summary>A plan counts as high performance by its personality, so copies such as Ultimate Performance qualify too.</summary>
    private static bool IsHighPerformance(Guid id) => PowerPlans.ReadPersonality(id) == PowerPlans.PersonalityHighPerformance;

    private static Guid? TargetPlan(IReadOnlyList<PowerPlan> plans) =>
        plans.FirstOrDefault(p => p.Id == PowerPlans.HighPerformance)?.Id
        ?? plans.FirstOrDefault(p => IsHighPerformance(p.Id))?.Id;

    public override TweakReading Read()
    {
        var plans = PowerPlans.List();
        var activeId = PowerPlans.GetActive();
        var current = plans.FirstOrDefault(p => p.Id == activeId)?.Name ?? PowerPlans.ReadName(activeId);
        var snapshot = new Dictionary<string, string?> { ["scheme"] = activeId.ToString() };
        if (IsHighPerformance(activeId))
            return new(current, true, true, null, snapshot);
        if (TargetPlan(plans) is null)
            return new(current, false, false, "This PC does not offer a high-performance power plan.", snapshot);
        return new(current, false, true, null, snapshot);
    }

    public override void ApplyTarget() =>
        PowerPlans.SetActive(TargetPlan(PowerPlans.List()) ?? throw new InvalidOperationException("No high-performance plan is available."));

    public override void Restore(IReadOnlyDictionary<string, string?> snapshot)
    {
        if (snapshot.GetValueOrDefault("scheme") is { } s && Guid.TryParse(s, out var id))
            PowerPlans.SetActive(id);
    }
}

/// <summary>A DWORD in the registry with an on/off meaning and a Windows default when absent.</summary>
public abstract class RegistryToggleTweak : PerformanceTweak
{
    protected abstract RegistryHive Hive { get; }
    protected abstract string Key { get; }
    protected abstract string ValueName { get; }
    protected abstract int TargetValue { get; }

    /// <summary>How the current value is described. Null means the value does not exist.</summary>
    protected abstract string Describe(int? value);

    protected abstract bool IsAtTarget(int? value);

    protected virtual string? CheckAvailable() => null;

    public override string Source => $@"{(Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\{Key}\{ValueName}";

    public override TweakReading Read()
    {
        if (CheckAvailable() is { } reason) return Unavailable(reason);
        var value = RegistryValue.Get(Hive, Key, ValueName) as int?;
        return new(Describe(value), IsAtTarget(value), true, null,
            new Dictionary<string, string?> { ["value"] = value?.ToString(CultureInfo.InvariantCulture) });
    }

    public override void ApplyTarget() => RegistryValue.SetDword(Hive, Key, ValueName, TargetValue);

    public override void Restore(IReadOnlyDictionary<string, string?> snapshot)
    {
        var raw = snapshot.GetValueOrDefault("value");
        RegistryValue.RestoreDword(Hive, Key, ValueName, raw is null ? null : int.Parse(raw, CultureInfo.InvariantCulture));
    }
}

public sealed class GameModeTweak : RegistryToggleTweak
{
    public override string Id => "game-mode";
    public override string Name => "Game Mode";
    public override string Description => "Windows Game Mode, under Settings → Gaming → Game Mode.";
    public override string Effect => "Windows gives the game you're playing priority and holds back Windows Update installs and restart notifications while it runs.";
    public override string TradeOff => "Background apps get fewer resources while a game is running.";
    public override string Target => "On";
    public override bool RequiresElevation => false;
    public override bool RequiresRestart => false;
    public override string Compatibility => "Windows 10 1703+ and Windows 11.";
    protected override RegistryHive Hive => RegistryHive.CurrentUser;
    protected override string Key => @"Software\Microsoft\GameBar";
    protected override string ValueName => "AutoGameModeEnabled";
    protected override int TargetValue => 1;
    protected override string? CheckAvailable() => WindowsBuild < 15063 ? "Requires Windows 10 1703 or later." : null;
    protected override string Describe(int? value) => value switch { null => "On (Windows default)", 0 => "Off", _ => "On" };
    protected override bool IsAtTarget(int? value) => value is null or not 0;
}

public sealed class BackgroundRecordingTweak : RegistryToggleTweak
{
    public override string Id => "background-recording";
    public override string Name => "Background recording";
    public override string Description => "Xbox Game Bar's \"Record what happened\": continuous recording of recent gameplay so you can save a clip afterwards.";
    public override string Effect => "Stops Game Bar from encoding video in the background the whole time you play.";
    public override string TradeOff => "You can no longer save a clip of something that already happened. Manual recording still works.";
    public override string Target => "Off";
    public override bool RequiresElevation => false;
    public override bool RequiresRestart => false;
    public override bool ReducesFunctionality => true;
    public override string Compatibility => "Windows 10 and 11.";
    protected override RegistryHive Hive => RegistryHive.CurrentUser;
    protected override string Key => @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    protected override string ValueName => "HistoricalCaptureEnabled";
    protected override int TargetValue => 0;
    protected override string Describe(int? value) => value switch { null => "Off (Windows default)", 0 => "Off", _ => "On" };
    protected override bool IsAtTarget(int? value) => value is null or 0;
}

public sealed class GpuSchedulingTweak : RegistryToggleTweak
{
    public override string Id => "gpu-scheduling";
    public override string Name => "Hardware-accelerated GPU scheduling";
    public override string Description => "Under Settings → Display → Graphics. Lets the graphics card manage its own memory scheduling.";
    public override string Effect => "Moves GPU work scheduling from Windows to the graphics card, which Microsoft says can reduce latency. Some features, such as frame generation on recent NVIDIA cards, require it.";
    public override string TradeOff => "Needs a GPU and driver that support it (WDDM 2.7+); Windows ignores it otherwise. If a game or capture tool misbehaves, revert it.";
    public override string Target => "On";
    public override bool RequiresElevation => true;
    public override bool RequiresRestart => true;
    public override string Compatibility => "Windows 10 2004+ and Windows 11, with a supporting GPU driver.";
    protected override RegistryHive Hive => RegistryHive.LocalMachine;
    protected override string Key => @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    protected override string ValueName => "HwSchMode";
    protected override int TargetValue => 2;
    protected override string? CheckAvailable() => WindowsBuild < 19041 ? "Requires Windows 10 2004 or later." : null;
    protected override string Describe(int? value) => value switch { null => "Not set (driver default)", 2 => "On", 1 => "Off", _ => $"Unknown ({value})" };
    protected override bool IsAtTarget(int? value) => value == 2;
}

/// <summary>Turns off "Enhance pointer precision" (mouse acceleration).</summary>
public sealed class PointerPrecisionTweak : PerformanceTweak
{
    public override string Id => "pointer-precision";
    public override string Name => "Enhance pointer precision";
    public override string Description => "Mouse acceleration, under Settings → Bluetooth & devices → Mouse → Additional mouse settings.";
    public override string Effect => "The cursor moves the same distance for the same hand movement, however fast you move. Most competitive players aim with it off.";
    public override string TradeOff => "The pointer can feel slower on the desktop; raise the pointer speed if needed.";
    public override string Target => "Off";
    public override bool RequiresElevation => false;
    public override bool RequiresRestart => false;
    public override string Compatibility => "Windows 10 and 11.";
    public override string Source => "SystemParametersInfo (SPI_GETMOUSE / SPI_SETMOUSE)";

    public override TweakReading Read()
    {
        var v = PointerPrecision.Get();
        return new(v[2] == 0 ? "Off" : "On", v[2] == 0, true, null,
            new Dictionary<string, string?> { ["mouse"] = string.Join(",", v) });
    }

    public override void ApplyTarget() => PointerPrecision.Set([0, 0, 0]);

    public override void Restore(IReadOnlyDictionary<string, string?> snapshot)
    {
        var parts = snapshot.GetValueOrDefault("mouse")?.Split(',');
        if (parts is { Length: 3 })
            PointerPrecision.Set(parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray());
    }
}

/// <summary>Disables the Network Data Usage monitoring driver (Ndu).</summary>
public sealed class NduTweak : PerformanceTweak
{
    public const string ServiceName = "Ndu";

    public override string Id => "ndu";
    public override string Name => "Network Data Usage monitor (Ndu)";
    public override string Description => "Ndu is the kernel driver that counts how much network data each app uses.";
    public override string Effect => "Removes per-app network accounting from the network path. Players often disable it when non-paged pool memory keeps growing during long sessions; compare the Non-paged pool reading above on your own PC.";
    public override string TradeOff => "Settings → Network & internet → Data usage stops counting. Takes effect after a restart.";
    public override string Target => "Disabled";
    public override bool RequiresElevation => true;
    public override bool RequiresRestart => true;
    public override bool ReducesFunctionality => true;
    public override string Compatibility => "Windows 10 and 11.";
    public override string Source => @"Service Control Manager (HKLM\SYSTEM\CurrentControlSet\Services\Ndu)";
    public override (string ModuleId, string Key)? Related => (Services.ServicesModule.ModuleId, ServiceName);

    public override TweakReading Read()
    {
        var mode = ServiceConfigurator.GetStartMode(ServiceName);
        if (mode is null) return Unavailable("The Ndu driver is not installed on this PC.");
        return new(Describe(mode.Value), mode == ServiceStartMode2.Disabled, true, null,
            new Dictionary<string, string?> { ["start"] = ((int)mode.Value).ToString(CultureInfo.InvariantCulture) });
    }

    public override void ApplyTarget() => ServiceConfigurator.SetStartMode(ServiceName, ServiceStartMode2.Disabled);

    public override void Restore(IReadOnlyDictionary<string, string?> snapshot)
    {
        if (snapshot.GetValueOrDefault("start") is { } s)
            ServiceConfigurator.SetStartMode(ServiceName, (ServiceStartMode2)int.Parse(s, CultureInfo.InvariantCulture));
    }

    internal static string Describe(ServiceStartMode2 mode) => mode switch
    {
        ServiceStartMode2.Automatic => "Enabled (Automatic)",
        ServiceStartMode2.AutomaticDelayed => "Enabled (Automatic, delayed)",
        ServiceStartMode2.Manual => "Manual",
        ServiceStartMode2.Disabled => "Disabled",
        _ => mode.ToString(),
    };
}

/// <summary>The settings that make up the game profile, in display order.</summary>
public sealed class GamingTweaks
{
    public GamingTweaks() : this(
    [
        new PowerPlanTweak(),
        new GameModeTweak(),
        new BackgroundRecordingTweak(),
        new GpuSchedulingTweak(),
        new PointerPrecisionTweak(),
        new NduTweak(),
    ]) { }

    public GamingTweaks(IReadOnlyList<PerformanceTweak> all) => All = all;

    public IReadOnlyList<PerformanceTweak> All { get; }

    public PerformanceTweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);
}
