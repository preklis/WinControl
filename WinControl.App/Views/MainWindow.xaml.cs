using System.Windows;
using WinControl.App.Services;
using WinControl.App.ViewModels;

namespace WinControl.App.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel, ThemeService theme)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => theme.ApplyTitleBar(this);
    }
}
