using CommunityToolkit.Mvvm.ComponentModel;

namespace WinControl.App.ViewModels;

public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }

    /// <summary>Called every time the page becomes visible.</summary>
    public virtual Task OnNavigatedToAsync() => Task.CompletedTask;
}

public sealed partial class NavItem : ObservableObject
{
    private readonly Func<PageViewModel> _factory;
    private PageViewModel? _page;

    public NavItem(string id, string title, string icon, string section, Func<PageViewModel> factory)
    {
        Id = id;
        Title = title;
        Icon = icon;
        Section = section;
        _factory = factory;
    }

    public string Id { get; }
    public string Title { get; }
    public string Icon { get; }
    public string Section { get; }

    [ObservableProperty]
    private string? _badge;

    public PageViewModel Page => _page ??= _factory();
}
