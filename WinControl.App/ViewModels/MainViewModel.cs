using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using WinControl.App.Services;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;
using WinControl.Modules;

namespace WinControl.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDiscoveryEngine _engine;
    private readonly IAppSettings _settings;

    public MainViewModel(IServiceProvider services, IDiscoveryEngine engine, Navigator navigator, IElevationService elevation, IAppSettings settings)
    {
        _engine = engine;
        _settings = settings;
        IsElevated = elevation.IsElevated;

        Items.Add(new NavItem("dashboard", "Dashboard", "\uE80F", "Overview", services.GetRequiredService<DashboardViewModel>));
        if (engine.GetModule(Modules.Gaming.GamingModule.ModuleId) is { } gaming)
            Items.Add(new NavItem("module:" + gaming.Descriptor.Id, gaming.Descriptor.Name, gaming.Descriptor.Icon, "Overview",
                services.GetRequiredService<GamingViewModel>));
        Items.Add(new NavItem("search", "Search", "\uE721", "Overview", services.GetRequiredService<SearchViewModel>));
        foreach (var m in engine.Modules.Where(m => m.Descriptor.Id != Modules.Gaming.GamingModule.ModuleId))
        {
            var module = m;
            Items.Add(new NavItem("module:" + m.Descriptor.Id, m.Descriptor.Name, m.Descriptor.Icon, "Modules",
                () => ActivatorUtilities.CreateInstance<ModuleViewModel>(services, module)));
        }
        Items.Add(new NavItem("history", "Change history", "\uE81C", "Management", services.GetRequiredService<HistoryViewModel>));
        Items.Add(new NavItem("backups", "Backups", "\uE8F1", "Management", services.GetRequiredService<BackupsViewModel>));
        Items.Add(new NavItem("operations", "Operations & roadmap", "\uE9D9", "Management", services.GetRequiredService<OperationsViewModel>)
        {
            Badge = $"{ModuleCatalog.Planned.Count} planned",
        });
        Items.Add(new NavItem("settings", "Settings", "\uE713", "Management", services.GetRequiredService<SettingsViewModel>));

        navigator.PageRequested += id => Ui.Run(() => SelectedItem = Items.FirstOrDefault(i => i.Id == id) ?? SelectedItem);
        navigator.ModuleRequested += (id, key) => Ui.Run(() =>
        {
            var item = Items.FirstOrDefault(i => i.Id == "module:" + id);
            if (item is null) return;
            SelectedItem = item;
            if (key is not null && item.Page is ModuleViewModel mvm)
                mvm.Reveal(key);
        });
        navigator.SearchRequested += text => Ui.Run(() =>
        {
            var item = Items.First(i => i.Id == "search");
            ((SearchViewModel)item.Page).Query = text;
            SelectedItem = item;
        });

        engine.ModuleStateChanged += (_, s) => Ui.Run(() => OnModuleState(s));
        settings.Changed += (_, _) => Ui.Run(() => OnPropertyChanged(nameof(ReadOnlyMode)));

        SelectedItem = Items[0];
    }

    public ObservableCollection<NavItem> Items { get; } = [];

    public bool IsElevated { get; }

    public bool ReadOnlyMode => _settings.ReadOnlyMode;

    [ObservableProperty]
    private NavItem? _selectedItem;

    [ObservableProperty]
    private PageViewModel? _currentPage;

    [ObservableProperty]
    private string _globalSearch = string.Empty;

    [ObservableProperty]
    private string _statusLine = "Ready";

    partial void OnSelectedItemChanged(NavItem? value)
    {
        if (value is null) return;
        CurrentPage = value.Page;
        _ = value.Page.OnNavigatedToAsync();
    }

    [RelayCommand]
    private void RunGlobalSearch()
    {
        var item = Items.First(i => i.Id == "search");
        ((SearchViewModel)item.Page).Query = GlobalSearch;
        SelectedItem = item;
    }

    private void OnModuleState(ModuleScanState state)
    {
        var item = Items.FirstOrDefault(i => i.Id == "module:" + state.ModuleId);
        if (item is not null)
            item.Badge = state.Status switch
            {
                ScanStatus.Scanning => "…",
                ScanStatus.Failed => "error",
                ScanStatus.NotScanned => null,
                _ => state.ComponentCount.ToString("N0"),
            };

        var states = _engine.States;
        var scanning = states.Count(s => s.Status == ScanStatus.Scanning);
        StatusLine = scanning > 0
            ? $"Scanning {scanning} module(s)…"
            : $"{states.Sum(s => s.ComponentCount):N0} components discovered";
    }
}
