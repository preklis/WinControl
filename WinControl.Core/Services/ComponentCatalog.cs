using System.Collections.Concurrent;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Core.Services;

/// <summary>Thread-safe in-memory index of discovered components, used for global search.</summary>
public sealed class ComponentCatalog : IComponentCatalog
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<ComponentInfo>> _byModule = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler<string>? ModuleUpdated;

    public int TotalCount => _byModule.Values.Sum(l => l.Count);

    public void Replace(string moduleId, IReadOnlyList<ComponentInfo> components)
    {
        _byModule[moduleId] = components;
        ModuleUpdated?.Invoke(this, moduleId);
    }

    public IReadOnlyList<ComponentInfo> GetModule(string moduleId) =>
        _byModule.TryGetValue(moduleId, out var list) ? list : [];

    public ComponentInfo? Find(string moduleId, string key) =>
        GetModule(moduleId).FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<ComponentInfo> Search(ComponentQuery query)
    {
        IEnumerable<ComponentInfo> source = query.ModuleId is null
            ? _byModule.Values.SelectMany(l => l)
            : GetModule(query.ModuleId);

        if (query.Category is not null)
            source = source.Where(c => string.Equals(c.Category, query.Category, StringComparison.OrdinalIgnoreCase));
        if (query.RequiredState is { } state && state != ComponentState.None)
            source = source.Where(c => (c.State & state) == state);
        if (query.ProtectedOnly == true)
            source = source.Where(c => c.IsProtected);

        var tokens = Tokenize(query.Text);
        if (tokens.Length == 0)
            return source.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).Take(query.Limit).ToList();

        return source
            .Select(c => (Component: c, Score: Score(c, tokens)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Component.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(query.Limit)
            .Select(x => x.Component)
            .ToList();
    }

    internal static string[] Tokenize(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Every token must match somewhere; matches on names rank above description matches.</summary>
    internal static int Score(ComponentInfo c, string[] tokens)
    {
        var total = 0;
        foreach (var t in tokens)
        {
            var s = 0;
            if (Eq(c.Name, t) || Eq(c.Key, t) || Eq(c.DisplayName, t)) s = 100;
            else if (Starts(c.Name, t) || Starts(c.DisplayName, t)) s = 60;
            else if (Has(c.Name, t) || Has(c.DisplayName, t) || Has(c.Key, t)) s = 40;
            else if (Has(c.Category, t)) s = 20;
            else if (Has(c.Description, t)) s = 10;
            else if (c.Properties.Any(p => Has(p.Value, t))) s = 5;

            if (s == 0) return 0;
            total += s;
        }
        return total;
    }

    private static bool Eq(string? a, string b) => a is not null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static bool Starts(string? a, string b) => a is not null && a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    private static bool Has(string? a, string b) => a is not null && a.Contains(b, StringComparison.OrdinalIgnoreCase);
}
