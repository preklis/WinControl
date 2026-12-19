using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace WinControl.App.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>Persisted UI preferences (theme only; safety settings are never persisted, read-only mode always starts on).</summary>
public sealed class UserPreferences
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinControl", "preferences.json");

    public AppTheme Theme { get; set; } = AppTheme.System;

    public static UserPreferences Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}

/// <summary>Switches between light and dark using the WPF Fluent theme plus the app palette.</summary>
public sealed partial class ThemeService(UserPreferences preferences)
{
    public AppTheme Current => preferences.Theme;

    public bool IsDark { get; private set; }

    public event EventHandler? Changed;

    public void Apply(AppTheme theme)
    {
        preferences.Theme = theme;
        try { preferences.Save(); } catch (IOException) { }

        IsDark = theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemUsesDarkTheme(),
        };

        var app = Application.Current;
        app.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;

        var dictionaries = app.Resources.MergedDictionaries;
        var palette = dictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("/Themes/Palette.", StringComparison.Ordinal) == true);
        var replacement = new ResourceDictionary { Source = new Uri($"/WinControl;component/Themes/Palette.{(IsDark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (palette is null) dictionaries.Add(replacement);
        else dictionaries[dictionaries.IndexOf(palette)] = replacement;

        foreach (Window w in app.Windows)
            ApplyTitleBar(w);

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Makes the native title bar match the theme (Windows 10 20H1+ and Windows 11).</summary>
    public void ApplyTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;
        var value = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref value, sizeof(int));
    }

    private static bool SystemUsesDarkTheme() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
