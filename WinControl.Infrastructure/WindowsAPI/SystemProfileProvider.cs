using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>
/// Detects OS edition/build/architecture and hardware. Each source is queried independently;
/// a failing source produces a warning and leaves its fields empty instead of failing the whole profile.
/// </summary>
public sealed class SystemProfileProvider(IElevationService elevation, ILogger<SystemProfileProvider> logger) : ISystemProfileProvider
{
    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public Task<SystemProfile> GetProfileAsync(CancellationToken cancellationToken = default) => Task.Run(() => Build(cancellationToken), cancellationToken);

    private SystemProfile Build(CancellationToken ct)
    {
        var warnings = new List<string>();
        var p = new SystemProfile
        {
            ComputerName = Environment.MachineName,
            UserName = $"{Environment.UserDomainName}\\{Environment.UserName}",
            IsElevated = elevation.IsElevated,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
        };

        Try("registry CurrentVersion", () =>
        {
            int.TryParse(RegistryReader.GetString(CurrentVersionKey, "CurrentBuildNumber"), out var build);
            var displayVersion = RegistryReader.GetString(CurrentVersionKey, "DisplayVersion")
                                 ?? RegistryReader.GetString(CurrentVersionKey, "ReleaseId") ?? string.Empty;
            p = p with
            {
                Build = build,
                Ubr = RegistryReader.GetInt(CurrentVersionKey, "UBR") ?? 0,
                EditionId = RegistryReader.GetString(CurrentVersionKey, "EditionID") ?? string.Empty,
                DisplayVersion = displayVersion,
                IsServer = string.Equals(RegistryReader.GetString(CurrentVersionKey, "InstallationType"), "Server", StringComparison.OrdinalIgnoreCase),
            };
        });

        // Windows 11 still reports "Windows 10" in ProductName; the build number is authoritative.
        p = p with { OsFamily = p.IsServer ? "Windows Server" : p.Build >= 22000 ? "Windows 11" : p.Build >= 10240 ? "Windows 10" : "Unsupported Windows" };

        Try("Win32_OperatingSystem", () =>
        {
            var os = WmiClient.QueryFirst("SELECT Caption, InstallDate, LastBootUpTime FROM Win32_OperatingSystem");
            if (os is null) return;
            p = p with
            {
                OsCaption = os.GetString("Caption")?.Trim() ?? string.Empty,
                InstallDate = os.GetDate("InstallDate"),
                LastBoot = os.GetDate("LastBootUpTime"),
            };
        });

        Try("Win32_ComputerSystem", () =>
        {
            var cs = WmiClient.QueryFirst("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem");
            if (cs is null) return;
            p = p with
            {
                Manufacturer = cs.GetString("Manufacturer")?.Trim() ?? string.Empty,
                Model = cs.GetString("Model")?.Trim() ?? string.Empty,
                TotalMemoryBytes = (ulong)(cs.GetInt64("TotalPhysicalMemory") ?? 0),
            };
        });

        Try("Win32_Processor", () =>
        {
            var cpus = WmiClient.Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor", cancellationToken: ct);
            p = p with
            {
                Processor = string.Join(" + ", cpus.Select(c => c.GetString("Name")?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Distinct()),
                PhysicalCores = (int)cpus.Sum(c => c.GetInt64("NumberOfCores") ?? 0),
                LogicalProcessors = (int)cpus.Sum(c => c.GetInt64("NumberOfLogicalProcessors") ?? 0),
            };
        });

        Try("Win32_VideoController", () =>
        {
            var gpus = WmiClient.Query("SELECT Name FROM Win32_VideoController", cancellationToken: ct);
            p = p with { Gpus = gpus.Select(g => g.GetString("Name")?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().ToList() };
        });

        Try("Win32_BIOS", () =>
        {
            var bios = WmiClient.QueryFirst("SELECT Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS");
            if (bios is null) return;
            p = p with { BiosVersion = $"{bios.GetString("Manufacturer")?.Trim()} {bios.GetString("SMBIOSBIOSVersion")?.Trim()}".Trim() };
        });

        Try("firmware type", () =>
        {
            var fw = RegistryReader.GetInt(@"SYSTEM\CurrentControlSet\Control", "PEFirmwareType");
            p = p with { FirmwareType = fw switch { 1 => "BIOS (Legacy)", 2 => "UEFI", _ => "Unknown" } };
        });

        Try("Secure Boot state", () =>
        {
            var sb = RegistryReader.GetInt(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            p = p with { SecureBootEnabled = sb is null ? null : sb == 1 };
        });

        return p with { Warnings = warnings };

        void Try(string source, Action action)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                action();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "System profile source {Source} failed", source);
                warnings.Add($"{source}: {ex.Message}");
            }
        }
    }
}
