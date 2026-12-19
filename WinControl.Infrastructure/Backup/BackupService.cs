using System.Text.Json;
using WinControl.Core.Interfaces;
using WinControl.Core.Models;

namespace WinControl.Infrastructure.Backup;

/// <summary>
/// Shared helper for management providers: snapshot a component's original configuration
/// before changing it, and record every attempted change in the history.
/// </summary>
public sealed class BackupService(IBackupStore backups, IChangeHistoryStore history, IElevationService elevation)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public Task<long> BackupAsync<T>(string moduleId, string componentKey, string description, T payload, CancellationToken ct = default) =>
        backups.AddAsync(new BackupRecord
        {
            CreatedAt = DateTimeOffset.UtcNow,
            ModuleId = moduleId,
            ComponentKey = componentKey,
            Description = description,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
        }, ct);

    public static T? ReadPayload<T>(BackupRecord backup) => JsonSerializer.Deserialize<T>(backup.PayloadJson, Json);

    public Task<long> RecordAsync(ChangePreview preview, OperationResult result, object? before, object? after, CancellationToken ct = default) =>
        history.AddAsync(new ChangeRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            ModuleId = preview.Component.ModuleId,
            ComponentKey = preview.Component.Key,
            OperationId = preview.Request.OperationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before, Json),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after, Json),
            Outcome = result.Outcome,
            Message = result.Message,
            UserName = $"{Environment.UserDomainName}\\{Environment.UserName}",
            Elevated = elevation.IsElevated,
            BackupId = result.BackupId,
        }, ct);
}
