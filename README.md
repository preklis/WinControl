# WinControl

Control every feature on Windows using WinControl.

WinControl is a Windows 10/11 system control center. It discovers, inventories, monitors and (eventually) manages the configurable components of the operating system. Discovery comes first. Every module reads real data from Windows, nothing is hardcoded, and the app reports exactly which operations are implemented.

> **Status: early development.** The architecture, database, discovery engine, UI shell and the first module (Services & Driver Services, read-only) are implemented. **No module can modify the system yet.** All other modules are planned and appear in the app as "Not implemented".

## Implemented

| Area | State |
|---|---|
| Solution, architecture, DI, MVVM, structured logging | Done |
| SQLite persistence (scan snapshots, change history, backups) with migrations | Done |
| Discovery engine (background, parallel, per-module failure isolation) | Done |
| System profile (edition, build, Windows 10/11, architecture, CPU, RAM, GPU, firmware, Secure Boot, elevation) | Done |
| UI shell: dashboard, module pages, global search, history, backups, operations matrix, settings, light/dark theme | Done |
| Safety framework: read-only mode (on by default), protection, elevation and implementation checks | Done (no operations use it yet) |
| **Services & Driver Services**: discovery | Done |
| Services & Driver Services: start/stop/start-type changes | Planned |

### Services & Driver Services module

Lists every entry registered with the Service Control Manager: Win32 services, per-user service templates and instances, and kernel/file-system driver services such as **Ndu**.

| Operation | Status | Admin | Notes |
|---|---|---|---|
| Inventory | Implemented | No | Read-only. |
| Start / Stop / Restart | Planned | Yes | |
| Change start type | Planned | Yes | Will back up the original value first. Boot/System drivers and protected services will be refused. |
| Restore from backup | Planned | Yes | |
| Delete service | Not supported | – | Deliberately not offered. |

Data sources:
- `HKLM\SYSTEM\CurrentControlSet\Services`: configuration (type, start, error control, image path, account, dependencies, triggers, protection level, SID type, privileges).
- The Service Control Manager: runtime status.
- WMI `Win32_Service`: process IDs.
- `SHLoadIndirectString`: localized names and descriptions. INF-style strings fall back to their embedded default text. Strings that can't be resolved are shown raw, never invented.

Protection is based on evidence: `LaunchProtected` (protected/antimalware services), `ErrorControl` Severe/Critical, Boot/System start drivers, plus a conservative list of core security, storage and recovery components. Components with no risk signal are shown as **NotAssessed**, never as "safe".

Compatibility: Windows 10 1507+ and Windows 11, x64.

## Download

Get `WinControl.exe` from [Releases](https://github.com/preklis/WinControl/releases). It's a single self-contained file: no installer, and no .NET needed. Double-click it to run. It runs as a normal user, and inspection needs no administrator rights.

The exe isn't code-signed yet, so Windows SmartScreen may warn you the first time. Choose **More info → Run anyway**. Each release lists the SHA-256 checksum so you can verify the file.

To build the exe yourself:

```powershell
dotnet publish WinControl.App -p:PublishProfile=win-x64-singlefile   # → publish\win-x64\WinControl.exe
```

## Requirements

- Windows 10 or 11, x64
- .NET 10 SDK to build. The app runs **unelevated** by default, and inspection never needs administrator rights.

## Build, run and test

```powershell
dotnet build WinControl.slnx
dotnet run --project WinControl.App

# all tests (unit + read-only integration tests against this machine)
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
WinControl.Tests           xUnit unit tests + live read-only integration tests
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

- Read-only mode is on at every start.
- Nothing is changed without a preview, confirmation and a backup of the original configuration.
- Security, boot, storage and recovery components are never disabled automatically.
- A component's name alone is never taken as proof that it is safe to disable.
- No undocumented destructive operations.

## Roadmap

Drivers, Devices, Optional Features, Capabilities, Installed Applications, AppX, Scheduled Tasks, Registry, Startup, Network, Firewall, Privacy, Security, Certificates, Windows Update, Power, CPU, GPU, Memory, Storage, Boot, Windows UI, Processes, Policies, Maintenance, Recovery, Bluetooth/USB, Audio, Printing, Virtualization, Accessibility, File System, Environment Variables, Shell Extensions, Developer Features.

## License

GPL-3.0. See [LICENSE](LICENSE).
