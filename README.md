# WinControl

Performance and system control for Windows 10 and 11.

WinControl shows live load on your PC (CPU, memory, GPU, non-paged pool), compares the settings that affect games to a game profile, and lets you change them, plus Windows services and driver services such as **Ndu**. Every change is previewed, backed up first, verified after it's applied, written to the change history, and can be reverted. Everything shown is read from Windows; nothing is hardcoded, and the app shows which operations are implemented.

> **Status: early development (0.2).** Gaming and Services & Driver Services can change the system. The other modules on the roadmap appear in the app as "Not implemented".

WinControl asks for administrator rights when it opens, because most of these settings live in machine-wide configuration.

## Gaming

Each setting is read from Windows and shown next to its game-profile value, what it does, what you give up, and whether it needs admin rights or a restart. Apply one setting at a time or the whole profile; **Revert** puts back the exact value saved before the change.

| Setting | Game profile | Stored in | Admin | Restart |
|---|---|---|---|---|
| Power plan | High performance (an Ultimate Performance plan also counts) | Power plans (powrprof API), matched by the plan's personality | No | No |
| Game Mode | On | `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled` | No | No |
| Background recording (Game Bar "Record what happened") | Off | `HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR\HistoricalCaptureEnabled` | No | No |
| Hardware-accelerated GPU scheduling | On | `HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode` | Yes | Yes |
| Enhance pointer precision | Off | `SystemParametersInfo` (SPI_GETMOUSE / SPI_SETMOUSE) | No | No |
| Network Data Usage monitor (Ndu) | Disabled | Service Control Manager | Yes | Yes |

Settings that don't exist on a PC (for example, no high-performance plan on Modern Standby laptops) are shown as **Not available** and can't be applied. If Windows doesn't keep a new value, WinControl puts the original back and says so.

Live readings come from `GetSystemTimes` (CPU), `GlobalMemoryStatusEx` (memory), `GetPerformanceInfo` (commit and non-paged pool) and the `GPU Engine` performance counters (busiest engine, as in Task Manager).

## Services & Driver Services

Lists every entry registered with the Service Control Manager: Win32 services, per-user service templates and instances, and kernel/file-system driver services such as Ndu.

| Operation | Status | Admin | Notes |
|---|---|---|---|
| Inventory | Implemented | No | |
| Start / Stop / Restart | Implemented | Yes | Running services that depend on it are listed in the preview and stopped first. Lasts until the next restart. Drivers are not started or stopped at runtime. |
| Change start type | Implemented | Yes | Automatic, Automatic (Delayed Start), Manual or Disabled. The original value is backed up first and checked afterwards. Drivers apply it after a restart. |
| Restore start type | Implemented | Yes | From the details pane or the Backups page. |
| Delete service | Not supported | – | Deliberately not offered. |

WinControl refuses to change Boot/System start drivers and per-user service templates, and won't stop or disable protected services.

Data sources:
- `HKLM\SYSTEM\CurrentControlSet\Services`: configuration (type, start, error control, image path, account, dependencies, triggers, protection level, SID type, privileges).
- The Service Control Manager: runtime status, and every change (`ChangeServiceConfig`, `ChangeServiceConfig2`, `ControlService`).
- WMI `Win32_Service`: process IDs.
- `SHLoadIndirectString`: localized names and descriptions. INF-style strings fall back to their embedded default text. Strings that can't be resolved are shown raw, never invented.

Protection is based on evidence: `LaunchProtected` (protected/antimalware services), `ErrorControl` Severe/Critical, Boot/System start drivers, plus a conservative list of core security, storage and recovery components. Components with no risk signal are shown as **NotAssessed**, never as "safe".

Compatibility: Windows 10 1507+ and Windows 11, x64.

## Download and install

Get `WinControl-<version>-x64.msi` from [Releases](https://github.com/preklis/WinControl/releases) and run it. It installs to `Program Files\WinControl`, adds a Start menu shortcut and an entry in **Settings → Apps** for uninstalling, and upgrades older versions in place. No .NET installation is needed.

The installer isn't code-signed yet, so Windows SmartScreen may warn you the first time. Choose **More info → Run anyway**. Each release lists the SHA-256 checksum so you can verify the file.

Uninstalling removes the program but keeps your data in `%LOCALAPPDATA%\WinControl` (history, backups, logs), so saved values can still be restored after a reinstall.

To build the installer yourself:

```powershell
.\installer\build.ps1   # → publish\installer\WinControl-<version>-x64.msi
```

It publishes the app self-contained to `publish\app`, then builds the MSI with WiX Toolset 5, which is restored from NuGet.

## Requirements

- Windows 10 (1809+) or 11, x64
- .NET 10 SDK to build

## Build, run and test

```powershell
dotnet build WinControl.slnx
dotnet run --project WinControl.App   # prompts for administrator rights

# all tests (unit + integration tests that read this machine and never change it)
dotnet test
# only integration tests
dotnet test --filter Category=Integration
```

Data is stored in `%LOCALAPPDATA%\WinControl\`: `wincontrol.db` and `logs\`.

## Architecture

```
WinControl.Core            models, contracts, discovery engine, catalog/search, safety guard (no Windows calls)
WinControl.Infrastructure  SQLite, WMI/CIM, registry, Win32 API, PowerShell runner, backup/history helper
WinControl.Modules         one folder per module; modules are registered automatically by reflection
WinControl.App             WPF (MVVM, CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting, Serilog)
WinControl.Tests           xUnit unit tests + live integration tests (read and preview only)
```

Every module implements `IManagementModule`:

- `ModuleDescriptor`: name, data sources, compatibility, and **every operation with its implementation status** (`Implemented` / `Planned` / `NotSupported`).
- `IDiscoveryProvider`: read-only inventory. Must never modify the system.
- `IManagementProvider?`: `null` for read-only modules. Otherwise `Preview → Apply → Restore`. `Apply` must back up first, run `SafetyGuard`, and record the change in the history.

Component states are independent flags: `Discovered`, `Available`, `Installed`, `Enabled`, `Disabled`, `Running`, `Stopped`, `Paused` and `StateUnknown`. Providers only set the flags they actually observed.

### Adding a module

1. Create `WinControl.Modules/<Name>/` with a discovery provider and a class implementing `IManagementModule`.
2. Remove the matching entry from `ModuleCatalog.Planned`.
3. Add unit tests for the mapping, plus an integration test against the live system.

## Safety principles

- Every change goes through one path: preview → confirm → back up → apply → verify (roll back if Windows did not keep it) → record → revert.
- Inspect-only mode (Settings) blocks all changes when you just want to look.
- Nothing is changed without a preview, confirmation and a backup of the original configuration.
- Security, boot, storage and recovery components are never disabled automatically.
- A component's name alone is never taken as proof that it is safe to disable.
- No undocumented destructive operations.

## Roadmap

Drivers, Devices, Startup apps, Optional Features, Capabilities, Installed Applications, AppX, Scheduled Tasks, Registry, Network, Firewall, Privacy, Security, Certificates, Windows Update, Power, CPU, GPU, Memory, Storage, Boot, Windows UI, Processes, Policies, Maintenance, Recovery, Bluetooth/USB, Audio, Printing, Virtualization, Accessibility, File System, Environment Variables, Shell Extensions, Developer Features.

## License

GPL-3.0. See [LICENSE](LICENSE).
