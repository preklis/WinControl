using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using WinControl.Core.Interfaces;

namespace WinControl.Infrastructure.WindowsAPI;

internal static partial class NativeMethods
{
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHLoadIndirectString(string pszSource, [Out] char[] pszOutBuf, uint cchOutBuf, nint ppvReserved);

    /// <summary>FIRMWARE_TYPE: 1 = BIOS, 2 = UEFI. Available since Windows 8.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetFirmwareType(out int firmwareType);
}

public static class Firmware
{
    public static string Detect() =>
        NativeMethods.GetFirmwareType(out var t)
            ? t switch { 1 => "BIOS (Legacy)", 2 => "UEFI", _ => "Unknown" }
            : "Unknown";
}

/// <summary>
/// Resolves "@%SystemRoot%\system32\foo.dll,-123" style strings, as used by services,
/// drivers, features and tasks for localized display names and descriptions.
/// </summary>
public static class IndirectString
{
    public static string? Resolve(string? value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '@')
            return value;

        var buffer = new char[2048];
        var hr = NativeMethods.SHLoadIndirectString(Environment.ExpandEnvironmentVariables(value), buffer, (uint)buffer.Length, 0);
        if (hr != 0)
        {
            // Driver entries use the INF form "@file.inf,%StrKey%;Default text", which SHLoadIndirectString
            // does not resolve, and some references carry a ";Default text" suffix. That text is the
            // default written at install time.
            var semi = value.IndexOf(';');
            if (semi > 0 && semi < value.Length - 1)
                return value[(semi + 1)..];
            return null; // Unresolvable: report nothing rather than a raw resource reference.
        }

        var len = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, len < 0 ? buffer.Length : len);
    }
}

public sealed class ElevationService : IElevationService
{
    public bool IsElevated { get; } = Detect();

    private static bool Detect()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
