using WinControl.Core.Models;

namespace WinControl.Core.Interfaces;

public interface ISystemProfileProvider
{
    Task<SystemProfile> GetProfileAsync(CancellationToken cancellationToken = default);
}

public interface IElevationService
{
    bool IsElevated { get; }
}

/// <summary>Application-wide settings that affect safety behaviour.</summary>
public interface IAppSettings
{
    /// <summary>When true, every modification is refused ("inspect-only"). Off by default.</summary>
    bool ReadOnlyMode { get; set; }

    event EventHandler? Changed;
}
