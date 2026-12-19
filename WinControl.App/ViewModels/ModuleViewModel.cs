using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Infrastructure.WindowsAPI;
using WinControl.Modules.Services;

namespace WinControl.App.ViewModels;

public sealed record FilterOption(string Name, Func<ComponentInfo, bool> Predicate)
{
    public override string ToString() => Name;
}

public sealed record StartModeOption(ServiceStartMode2 Mode, string Name)
{
    public override string ToString() => Name;
}

public sealed record PropertyGroup(string Name, IReadOnlyList<ComponentProperty> Items);

/// <summary>Generic page for any module: list, filters, search and component details.</summary>
public sealed partial class ModuleViewModel : PageViewModel
{
    private const string AllCategories = "All categories";
    private readonly IManagementModule _module;
    private readonly IDiscoveryEngine _engine;
    private readonly IComponentCatalog _catalog;
    private readonly ChangeRunner _runner;
    private bool _suspendRefresh;

    public ModuleViewModel(IManagementModule module, IDiscoveryEngine engine, IComponentCatalog catalog, ChangeRunner runner)
    {
        _module = module;
        _engine = engine;
        _catalog = catalog;
        _runner = runner;

        View = CollectionViewSource.GetDefaultView(Items);
        View.Filter = o => o is ComponentInfo c && Matches(c);
        View.SortDescriptions.Add(new SortDescription(nameof(ComponentInfo.Title), ListSortDirection.Ascending));

        StateFilters =
        [
            new("All states", _ => true),
            new("Running", c => c.State.HasFlag(ComponentState.Running)),
            new("Stopped", c => c.State.HasFlag(ComponentState.Stopped)),
            new("Enabled", c => c.State.HasFlag(ComponentState.Enabled)),
            new("Disabled", c => c.State.HasFlag(ComponentState.Disabled)),
            new("State unknown", c => c.State.HasFlag(ComponentState.StateUnknown)),
            new("Protected", c => c.IsProtected),
            new("Has dependents", c => c.Dependencies.Any(d => d.Direction == DependencyDirection.RequiredBy)),
        ];
        _selectedStateFilter = StateFilters[0];

        catalog.ModuleUpdated += (_, id) =>
        {
            if (string.Equals(id, module.Descriptor.Id, StringComparison.OrdinalIgnoreCase))
                Ui.Run(Load);
        };
        engine.ModuleStateChanged += (_, s) =>
        {
            if (string.Equals(s.ModuleId, module.Descriptor.Id, StringComparison.OrdinalIgnoreCase))
                Ui.Run(() => ScanState = s);
        };
        ScanState = engine.States.First(s => s.ModuleId == module.Descriptor.Id);
        Load();
    }

    public override string Title => _module.Descriptor.Name;

    public ModuleDescriptor Descriptor => _module.Descriptor;

    public bool IsReadOnlyModule => _module.Management is null;

    /// <summary>Services get start/stop/start-type actions in the details pane.</summary>
    public bool HasServiceActions => _module.Descriptor.Id == ServicesModule.ModuleId && _module.Management is not null;

    public IReadOnlyList<StartModeOption> StartModes { get; } =
        ServiceManagementProvider.SelectableModes.Select(m => new StartModeOption(m, ServiceManagementProvider.ModeName(m))).ToList();

    [ObservableProperty]
    private StartModeOption? _selectedStartMode;

    [ObservableProperty]
    private string? _lastResult;

    private bool _isBusy;

    public ObservableCollection<ComponentInfo> Items { get; } = [];

    public ICollectionView View { get; }

    public ObservableCollection<string> Categories { get; } = [AllCategories];

    public IReadOnlyList<FilterOption> StateFilters { get; }

    [ObservableProperty]
    private ModuleScanState? _scanState;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedCategory = AllCategories;

    [ObservableProperty]
    private FilterOption _selectedStateFilter;

    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(PropertyGroups), nameof(DependsOn), nameof(RequiredBy), nameof(StateFlags))]
    private ComponentInfo? _selectedComponent;

    partial void OnSelectedComponentChanged(ComponentInfo? value)
    {
        if (!HasServiceActions || value is null) return;
        var current = ServiceConfigurator.GetStartMode(value.Key);
        SelectedStartMode = StartModes.FirstOrDefault(o => o.Mode == current);
    }

    private async Task RunAsync(string operation, Dictionary<string, string>? args = null)
    {
        if (SelectedComponent is not { } c || _isBusy) return;
        _isBusy = true;
        try
        {
            var results = await _runner.RunAsync(_module, c, new OperationRequest(operation, args));
            if (results.Count > 0) LastResult = ChangeRunner.Summarize(results);
        }
        finally { _isBusy = false; }
    }

    [RelayCommand]
    private Task StartServiceAsync() => RunAsync("start");

    [RelayCommand]
    private Task StopServiceAsync() => RunAsync("stop");

    [RelayCommand]
    private Task RestartServiceAsync() => RunAsync("restart");

    [RelayCommand]
    private Task SetStartTypeAsync() => SelectedStartMode is { } m
        ? RunAsync("set-start-type", new() { [ServiceManagementProvider.ModeArgument] = m.Mode.ToString() })
        : Task.CompletedTask;

    [RelayCommand]
    private Task RestoreStartTypeAsync() => RunAsync("restore");

    public bool HasSelection => SelectedComponent is not null;

    public IReadOnlyList<PropertyGroup> PropertyGroups =>
        SelectedComponent?.Properties.GroupBy(p => p.Group).Select(g => new PropertyGroup(g.Key, g.ToList())).ToList() ?? [];

    public IReadOnlyList<ComponentDependency> DependsOn =>
        SelectedComponent?.Dependencies.Where(d => d.Direction == DependencyDirection.DependsOn).ToList() ?? [];

    public IReadOnlyList<ComponentDependency> RequiredBy =>
        SelectedComponent?.Dependencies.Where(d => d.Direction == DependencyDirection.RequiredBy).ToList() ?? [];

    public IReadOnlyList<string> StateFlags =>
        SelectedComponent?.State.Flags().Select(f => f.ToString()).ToList() ?? [];

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedCategoryChanged(string value) => Refresh();
    partial void OnSelectedStateFilterChanged(FilterOption value) => Refresh();

    [RelayCommand]
    private async Task RescanAsync() => await _engine.ScanModuleAsync(_module.Descriptor.Id);

    [RelayCommand]
    private void OpenDependency(ComponentDependency? dependency)
    {
        if (dependency is null) return;
        if (string.Equals(dependency.TargetModuleId, _module.Descriptor.Id, StringComparison.OrdinalIgnoreCase))
            Reveal(dependency.TargetKey);
    }

    /// <summary>Selects a component, clearing filters that would hide it.</summary>
    public void Reveal(string key)
    {
        var item = Items.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
        if (item is null) return;
        if (!Matches(item))
        {
            _suspendRefresh = true;
            SearchText = string.Empty;
            SelectedCategory = AllCategories;
            SelectedStateFilter = StateFilters[0];
            _suspendRefresh = false;
            Refresh();
        }
        SelectedComponent = item;
    }

    private void Load()
    {
        var selectedKey = SelectedComponent?.Key;
        var components = _catalog.GetModule(_module.Descriptor.Id);

        Items.Clear();
        foreach (var c in components)
            Items.Add(c);

        var current = SelectedCategory;
        Categories.Clear();
        Categories.Add(AllCategories);
        foreach (var cat in components.Select(c => c.Category).Distinct().Order(StringComparer.CurrentCultureIgnoreCase))
            Categories.Add(cat);
        SelectedCategory = Categories.Contains(current) ? current : AllCategories;

        Refresh();
        SelectedComponent = selectedKey is null ? null : Items.FirstOrDefault(c => c.Key == selectedKey);
    }

    private bool Matches(ComponentInfo c)
    {
        if (SelectedCategory != AllCategories && !string.Equals(c.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!SelectedStateFilter.Predicate(c))
            return false;
        var tokens = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return tokens.All(t =>
            c.Name.Contains(t, StringComparison.OrdinalIgnoreCase) ||
            (c.DisplayName?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false) ||
            (c.Description?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private void Refresh()
    {
        if (_suspendRefresh) return;
        View.Refresh();
        var shown = View.Cast<object>().Count();
        CountText = shown == Items.Count ? $"{Items.Count:N0} items" : $"{shown:N0} of {Items.Count:N0} items";
    }
}
