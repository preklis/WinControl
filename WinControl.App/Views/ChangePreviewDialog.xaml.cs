using System.Windows;
using WinControl.Core.Models;

namespace WinControl.App.Views;

/// <summary>Shows exactly what will change before anything is applied. Returns true only when the user confirms.</summary>
public partial class ChangePreviewDialog : Window
{
    public ChangePreviewDialog(IReadOnlyList<ChangePreview> previews, string? heading = null)
    {
        InitializeComponent();
        Items.ItemsSource = previews;

        var runnable = previews.Count(p => !p.IsBlocked);
        Heading.Text = heading ?? (previews.Count == 1 ? previews[0].Operation.Name + ": " + previews[0].Component.Title : $"Review {previews.Count} changes");

        var notes = new List<string>();
        if (runnable < previews.Count) notes.Add($"{previews.Count - runnable} of {previews.Count} can't be applied (see below).");
        if (previews.Any(p => !p.IsBlocked && p.RequiresRestart)) notes.Add("Some changes finish after a restart.");
        notes.Add(previews.All(p => p.Operation.Id is "revert" or "restore")
            ? "This puts back the value saved before the last change."
            : previews.Any(p => p.Operation.Id is "set-start-type" or "apply")
                ? "The current values are saved first, so you can revert."
                : "This lasts until the next restart.");
        Subheading.Text = string.Join(" ", notes);

        if (runnable == 0)
        {
            ApplyButton.Visibility = Visibility.Collapsed;
            CancelButton.Content = "Close";
        }
        else if (previews.Count > 1)
        {
            ApplyButton.Content = $"Apply {runnable}";
        }
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
}
