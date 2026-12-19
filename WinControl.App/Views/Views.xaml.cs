using System.Windows.Controls;
using System.Windows.Input;
using WinControl.App.ViewModels;

namespace WinControl.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();
}

public partial class GamingView : UserControl
{
    public GamingView() => InitializeComponent();
}

public partial class TelemetryStrip : UserControl
{
    public TelemetryStrip() => InitializeComponent();
}

public partial class ModuleView : UserControl
{
    public ModuleView() => InitializeComponent();
}

public partial class SearchView : UserControl
{
    public SearchView() => InitializeComponent();

    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SearchViewModel vm && Grid.SelectedItem is SearchResult r)
            vm.OpenCommand.Execute(r);
    }
}

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();
}

public partial class BackupsView : UserControl
{
    public BackupsView() => InitializeComponent();
}

public partial class OperationsView : UserControl
{
    public OperationsView() => InitializeComponent();
}

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();
}
