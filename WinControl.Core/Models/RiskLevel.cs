namespace WinControl.Core.Models;

/// <summary>
/// Risk of modifying a component. "NotAssessed" is the default: WinControl never
/// claims a component is safe to change merely because no risk signal was found.
/// </summary>
public enum RiskLevel
{
    NotAssessed = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}
