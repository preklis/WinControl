using System.Windows;
using Microsoft.Extensions.Logging;
using WinControl.App.Views;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.App.Services;

/// <summary>Preview → confirm → apply → rescan, the one path every change in the UI goes through.</summary>
public sealed class ChangeRunner(IDiscoveryEngine engine, ILogger<ChangeRunner> logger)
{
    public async Task<IReadOnlyList<OperationResult>> RunAsync(
        IManagementModule module, IReadOnlyList<(ComponentInfo Component, OperationRequest Request)> items, string? heading = null)
    {
        if (module.Management is not { } management || items.Count == 0) return [];

        var previews = new List<ChangePreview>();
        foreach (var (component, request) in items)
            previews.Add(await management.PreviewAsync(component, request, CancellationToken.None));

        var dialog = new ChangePreviewDialog(previews, heading) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return [];

        var results = new List<OperationResult>();
        foreach (var preview in previews.Where(p => !p.IsBlocked))
        {
            try
            {
                results.Add(await management.ApplyAsync(preview, CancellationToken.None));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Applying {Op} to {Component} failed", preview.Request.OperationId, preview.Component.Id);
                results.Add(new OperationResult(OperationOutcome.Failed, $"{preview.Component.Title}: {ex.Message}"));
            }
        }

        // Re-read what changed, including related modules (e.g. Ndu appears in Services too).
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { module.Descriptor.Id };
        foreach (var p in previews)
            foreach (var d in p.Component.Dependencies)
                if (engine.GetModule(d.TargetModuleId) is not null) modules.Add(d.TargetModuleId);
        foreach (var id in modules)
            _ = engine.ScanModuleAsync(id);

        return results;
    }

    public Task<IReadOnlyList<OperationResult>> RunAsync(IManagementModule module, ComponentInfo component, OperationRequest request) =>
        RunAsync(module, [(component, request)]);

    public static string Summarize(IReadOnlyList<OperationResult> results)
    {
        if (results.Count == 0) return string.Empty;
        if (results.Count == 1) return results[0].Message;
        var ok = results.Count(r => r.Outcome == OperationOutcome.Succeeded);
        var text = $"{ok} of {results.Count} changes applied.";
        var problems = results.Where(r => r.Outcome != OperationOutcome.Succeeded).Select(r => r.Message).ToList();
        return problems.Count == 0 ? text : text + " " + string.Join(" ", problems);
    }
}
