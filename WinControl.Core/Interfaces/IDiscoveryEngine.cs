using WinControl.Core.Models;

namespace WinControl.Core.Interfaces;

/// <summary>Runs discovery providers in the background and maintains the component catalog.</summary>
public interface IDiscoveryEngine
{
    IReadOnlyList<IManagementModule> Modules { get; }

    SystemProfile? System { get; }

    IReadOnlyList<ModuleScanState> States { get; }

    event EventHandler<ModuleScanState>? ModuleStateChanged;

    event EventHandler<SystemProfile>? SystemProfileChanged;

    Task<SystemProfile> RefreshSystemProfileAsync(CancellationToken cancellationToken = default);

    Task ScanAllAsync(CancellationToken cancellationToken = default);

    Task<ModuleDiscoveryResult> ScanModuleAsync(string moduleId, CancellationToken cancellationToken = default);

    IManagementModule? GetModule(string moduleId);
}

/// <summary>Searchable in-memory index of everything discovered.</summary>
public interface IComponentCatalog
{
    event EventHandler<string>? ModuleUpdated;

    void Replace(string moduleId, IReadOnlyList<ComponentInfo> components);

    IReadOnlyList<ComponentInfo> GetModule(string moduleId);

    ComponentInfo? Find(string moduleId, string key);

    IReadOnlyList<ComponentInfo> Search(ComponentQuery query);

    int TotalCount { get; }
}

public sealed record ComponentQuery(
    string? Text = null,
    string? ModuleId = null,
    string? Category = null,
    ComponentState? RequiredState = null,
    bool? ProtectedOnly = null,
    int Limit = 1000);
