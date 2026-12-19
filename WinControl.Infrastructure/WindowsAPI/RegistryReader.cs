using Microsoft.Win32;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>Read-only registry helpers. Always uses the 64-bit view so results are correct on x64.</summary>
public static class RegistryReader
{
    public static RegistryKey OpenLocalMachine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public static object? GetValue(string subKey, string name)
    {
        using var hklm = OpenLocalMachine();
        using var key = hklm.OpenSubKey(subKey, writable: false);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static string? GetString(string subKey, string name) => GetValue(subKey, name) as string;

    public static int? GetInt(string subKey, string name) => GetValue(subKey, name) is int i ? i : null;

    /// <summary>Formats any registry value as display text.</summary>
    public static string? Format(object? value) => value switch
    {
        null => null,
        string s => s,
        string[] a => string.Join("; ", a),
        byte[] b => b.Length <= 64 ? Convert.ToHexString(b) : $"{Convert.ToHexString(b, 0, 64)}… ({b.Length} bytes)",
        int i => $"{i} (0x{i:X})",
        long l => $"{l} (0x{l:X})",
        _ => value.ToString(),
    };
}
