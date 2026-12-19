using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>Registry value access for a specific hive, used by settings that are plain documented registry values.</summary>
public static class RegistryValue
{
    public static RegistryKey OpenBase(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    public static object? Get(RegistryHive hive, string subKey, string name)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static void SetDword(RegistryHive hive, string subKey, string name, int value)
    {
        using var root = OpenBase(hive);
        using var key = root.CreateSubKey(subKey, writable: true);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    /// <summary>Restores a previously captured value: null deletes it (it did not exist before).</summary>
    public static void RestoreDword(RegistryHive hive, string subKey, string name, int? value)
    {
        if (value is { } v)
        {
            SetDword(hive, subKey, name, v);
            return;
        }
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>"Enhance pointer precision" (mouse acceleration) through SystemParametersInfo, applied live.</summary>
public static partial class PointerPrecision
{
    private const uint SPI_GETMOUSE = 0x0003;
    private const uint SPI_SETMOUSE = 0x0004;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, [In, Out] int[] values, uint winIni);

    /// <summary>[threshold1, threshold2, acceleration]. Acceleration 0 = off.</summary>
    public static int[] Get()
    {
        var v = new int[3];
        if (!SystemParametersInfo(SPI_GETMOUSE, 0, v, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not read mouse settings");
        return v;
    }

    public static void Set(int[] values)
    {
        if (values.Length != 3) throw new ArgumentException("Expected three values", nameof(values));
        if (!SystemParametersInfo(SPI_SETMOUSE, 0, (int[])values.Clone(), SPIF_UPDATEINIFILE | SPIF_SENDCHANGE))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not change mouse settings");
    }

    public static bool IsEnabled() => Get()[2] != 0;
}
