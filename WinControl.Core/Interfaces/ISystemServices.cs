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
    /// <summary>When true (the default), every modification is refused regardless of module support.</summary>
    bool ReadOnlyMode { get; set; }

    event EventHandler? Changed;
}
