using System.Management;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>Thin, read-only wrapper over WMI/CIM queries. Results are copied into plain dictionaries.</summary>
public static class WmiClient
{
    public const string CimV2 = @"root\cimv2";

    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string wql, string scope = CimV2, CancellationToken cancellationToken = default)
    {
        var options = new System.Management.EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(60) };
        using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), options);
        var list = new List<IReadOnlyDictionary<string, object?>>();
        using var results = searcher.Get();
        foreach (var obj in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (obj)
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in obj.Properties)
                    row[p.Name] = p.Value;
                list.Add(row);
            }
        }
        return list;
    }

    public static IReadOnlyDictionary<string, object?>? QueryFirst(string wql, string scope = CimV2) =>
        Query(wql, scope).FirstOrDefault();

    public static string? GetString(this IReadOnlyDictionary<string, object?> row, string name) =>
        row.TryGetValue(name, out var v) && v is not null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;

    public static long? GetInt64(this IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    public static bool? GetBool(this IReadOnlyDictionary<string, object?> row, string name) =>
        row.TryGetValue(name, out var v) && v is bool b ? b : null;

    /// <summary>Converts a CIM_DATETIME string to a DateTimeOffset.</summary>
    public static DateTimeOffset? GetDate(this IReadOnlyDictionary<string, object?> row, string name)
    {
        var s = row.GetString(name);
        if (string.IsNullOrEmpty(s)) return null;
        try { return ManagementDateTimeConverter.ToDateTime(s); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
