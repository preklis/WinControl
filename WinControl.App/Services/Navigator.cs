using System.Windows;

namespace WinControl.App.Services;

/// <summary>Decoupled navigation requests between pages and the shell.</summary>
public sealed class Navigator
{
    public event Action<string, string?>? ModuleRequested;

    public event Action<string>? SearchRequested;

    public event Action<string>? PageRequested;

    public void OpenModule(string moduleId, string? componentKey = null) => ModuleRequested?.Invoke(moduleId, componentKey);

    public void Search(string text) => SearchRequested?.Invoke(text);

    public void OpenPage(string pageId) => PageRequested?.Invoke(pageId);
}

public static class Ui
{
    /// <summary>Runs an action on the UI thread (synchronously if already there).</summary>
    public static void Run(Action action)
    {
        var d = Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }
}
