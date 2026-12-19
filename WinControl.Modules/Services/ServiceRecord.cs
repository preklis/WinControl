namespace WinControl.Modules.Services;

/// <summary>Raw service configuration as stored under HKLM\SYSTEM\CurrentControlSet\Services\&lt;name&gt;.</summary>
public sealed record ServiceRecord
{
    public required string Name { get; init; }
    public int Type { get; init; }
    public int? Start { get; init; }
    public int? ErrorControl { get; init; }
    public string? ImagePath { get; init; }
    public string? RawDisplayName { get; init; }
    public string? RawDescription { get; init; }
    public string? ObjectName { get; init; }
    public string? Group { get; init; }
    public string[] DependOnService { get; init; } = [];
    public string[] DependOnGroup { get; init; } = [];
    public bool DelayedAutoStart { get; init; }
    public int? LaunchProtected { get; init; }
    public int? ServiceSidType { get; init; }
    public string[] RequiredPrivileges { get; init; } = [];
    public bool HasTriggers { get; init; }
    public int? Tag { get; init; }
}

/// <summary>Decoding of the documented SERVICE_* constants (winsvc.h).</summary>
public static class ServiceConstants
{
    public const int KernelDriver = 0x1;
    public const int FileSystemDriver = 0x2;
    public const int Adapter = 0x4;
    public const int RecognizerDriver = 0x8;
    public const int Win32OwnProcess = 0x10;
    public const int Win32ShareProcess = 0x20;
    public const int UserService = 0x40;
    public const int UserServiceInstance = 0x80;
    public const int InteractiveProcess = 0x100;

    public static bool IsDriver(int type) => (type & (KernelDriver | FileSystemDriver | RecognizerDriver | Adapter)) != 0;

    public static bool IsUserServiceTemplate(int type) => (type & UserService) != 0 && (type & UserServiceInstance) == 0;

    public static string Category(int type) =>
        (type & KernelDriver) != 0 ? "Kernel driver"
        : (type & FileSystemDriver) != 0 ? "File system driver"
        : (type & RecognizerDriver) != 0 ? "Recognizer driver"
        : (type & Adapter) != 0 ? "Adapter"
        : (type & UserServiceInstance) != 0 ? "Per-user service instance"
        : (type & UserService) != 0 ? "Per-user service template"
        : (type & Win32OwnProcess) != 0 ? "Service (own process)"
        : (type & Win32ShareProcess) != 0 ? "Service (shared process)"
        : $"Other (type 0x{type:X})";

    public static string TypeFlags(int type)
    {
        var names = new List<string>();
        if ((type & KernelDriver) != 0) names.Add("KERNEL_DRIVER");
        if ((type & FileSystemDriver) != 0) names.Add("FILE_SYSTEM_DRIVER");
        if ((type & Adapter) != 0) names.Add("ADAPTER");
        if ((type & RecognizerDriver) != 0) names.Add("RECOGNIZER_DRIVER");
        if ((type & Win32OwnProcess) != 0) names.Add("WIN32_OWN_PROCESS");
        if ((type & Win32ShareProcess) != 0) names.Add("WIN32_SHARE_PROCESS");
        if ((type & UserService) != 0) names.Add("USER_SERVICE");
        if ((type & UserServiceInstance) != 0) names.Add("USERSERVICE_INSTANCE");
        if ((type & InteractiveProcess) != 0) names.Add("INTERACTIVE_PROCESS");
        return $"{string.Join(" | ", names)} (0x{type:X})";
    }

    public static string StartType(int? start, bool delayed, bool triggers)
    {
        var s = start switch
        {
            0 => "Boot",
            1 => "System",
            2 => delayed ? "Automatic (Delayed Start)" : "Automatic",
            3 => "Manual",
            4 => "Disabled",
            null => "Not set",
            _ => $"Unknown ({start})",
        };
        return triggers && start is 2 or 3 ? s + " (Trigger Start)" : s;
    }

    public static string ErrorControlName(int? value) => value switch
    {
        0 => "Ignore",
        1 => "Normal",
        2 => "Severe",
        3 => "Critical",
        null => "Not set",
        _ => $"Unknown ({value})",
    };

    public static string LaunchProtectedName(int? value) => value switch
    {
        null or 0 => "None",
        1 => "Windows",
        2 => "Windows Light",
        3 => "Antimalware Light",
        4 => "App (Light)",
        _ => $"Unknown ({value})",
    };

    public static string SidTypeName(int? value) => value switch
    {
        null => "Not set",
        0 => "None",
        1 => "Unrestricted",
        3 => "Restricted",
        _ => $"Unknown ({value})",
    };
}
