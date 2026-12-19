using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinControl.Infrastructure.WindowsAPI;

public sealed record PowerPlan(Guid Id, string Name, bool IsActive);

/// <summary>Power plans through the documented powrprof API (locale independent, no admin needed to switch).</summary>
public static partial class PowerPlans
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    private const uint ACCESS_SCHEME = 16;

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint rootPowerKey, out nint activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(nint rootPowerKey, in Guid schemeGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerEnumerate(nint rootPowerKey, nint schemeGuid, nint subGroupGuid, uint accessFlags, uint index, ref Guid buffer, ref uint bufferSize);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadFriendlyName(nint rootPowerKey, in Guid schemeGuid, nint subGroupGuid, nint settingGuid, nint buffer, ref uint bufferSize);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint mem);

    public static Guid GetActive()
    {
        var rc = PowerGetActiveScheme(0, out var ptr);
        if (rc != 0) throw new Win32Exception((int)rc, "Could not read the active power plan");
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    public static void SetActive(Guid scheme)
    {
        var rc = PowerSetActiveScheme(0, scheme);
        if (rc != 0) throw new Win32Exception((int)rc, $"Could not activate power plan {scheme}");
    }

    public static IReadOnlyList<PowerPlan> List()
    {
        var active = GetActive();
        var plans = new List<PowerPlan>();
        for (uint i = 0; ; i++)
        {
            var guid = Guid.Empty;
            var size = (uint)Marshal.SizeOf<Guid>();
            if (PowerEnumerate(0, 0, 0, ACCESS_SCHEME, i, ref guid, ref size) != 0)
                break; // ERROR_NO_MORE_ITEMS
            plans.Add(new PowerPlan(guid, ReadName(guid), guid == active));
        }
        return plans;
    }

    private static readonly Guid NoSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid SchemePersonality = new("245d8541-3943-4422-b025-13a784f679b7");

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, out uint acValueIndex);

    /// <summary>
    /// The plan's base personality (0 = Power saver, 1 = High performance, 2 = Balanced). Copies made with
    /// powercfg -duplicatescheme (e.g. most "Ultimate Performance" entries) keep their source's personality.
    /// </summary>
    public static uint? ReadPersonality(Guid scheme) =>
        PowerReadACValueIndex(0, scheme, NoSubgroup, SchemePersonality, out var v) == 0 ? v : null;

    public const uint PersonalityHighPerformance = 1;

    public static string ReadName(Guid scheme)
    {
        uint size = 0;
        if (PowerReadFriendlyName(0, scheme, 0, 0, 0, ref size) != 0 || size == 0)
            return scheme.ToString();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            return PowerReadFriendlyName(0, scheme, 0, 0, buffer, ref size) == 0
                ? Marshal.PtrToStringUni(buffer) ?? scheme.ToString()
                : scheme.ToString();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
