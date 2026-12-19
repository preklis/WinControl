using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace WinControl.Infrastructure.WindowsAPI;

/// <summary>Start types as stored in the registry "Start" value plus the delayed-auto flag.</summary>
public enum ServiceStartMode2
{
    Boot = 0,
    System = 1,
    Automatic = 2,
    Manual = 3,
    Disabled = 4,
    AutomaticDelayed = 102,
}

/// <summary>
/// Changes service configuration through the documented Service Control Manager API
/// (ChangeServiceConfig / ChangeServiceConfig2), never by editing the registry directly.
/// Requires administrator rights.
/// </summary>
public static partial class ServiceConfigurator
{
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_CONFIG = 0x0001;
    private const uint SERVICE_CHANGE_CONFIG = 0x0002;
    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
    private const uint SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3;

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManager(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenService(nint scm, string name, uint access);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig(nint service, uint type, uint start, uint errorControl,
        string? binaryPath, string? loadOrderGroup, nint tagId, string? dependencies, string? account, string? password, string? displayName);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2(nint service, uint infoLevel, ref int info);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);

    /// <summary>Reads the current start type from the registry (authoritative for SCM configuration).</summary>
    public static ServiceStartMode2? GetStartMode(string serviceName)
    {
        var key = $@"SYSTEM\CurrentControlSet\Services\{serviceName}";
        var start = RegistryReader.GetInt(key, "Start");
        if (start is null) return null;
        return start == 2 && RegistryReader.GetInt(key, "DelayedAutostart") == 1
            ? ServiceStartMode2.AutomaticDelayed
            : (ServiceStartMode2)start.Value;
    }

    public static void SetStartMode(string serviceName, ServiceStartMode2 mode)
    {
        var scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (scm == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not open the Service Control Manager");
        try
        {
            var svc = OpenService(scm, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_CONFIG);
            if (svc == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Could not open service '{serviceName}'");
            try
            {
                var start = mode == ServiceStartMode2.AutomaticDelayed ? 2u : (uint)mode;
                if (!ChangeServiceConfig(svc, SERVICE_NO_CHANGE, start, SERVICE_NO_CHANGE, null, null, 0, null, null, null, null))
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Could not change the start type of '{serviceName}'");

                // The delayed flag only applies to automatic services; clear it otherwise.
                if (mode is ServiceStartMode2.Automatic or ServiceStartMode2.AutomaticDelayed)
                {
                    var delayed = mode == ServiceStartMode2.AutomaticDelayed ? 1 : 0;
                    if (!ChangeServiceConfig2(svc, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, ref delayed))
                        throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Could not set delayed start for '{serviceName}'");
                }
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static ServiceControllerStatus? GetStatus(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status;
        }
        catch (InvalidOperationException) { return null; }
    }

    public static void Start(string serviceName, TimeSpan timeout)
    {
        using var sc = new ServiceController(serviceName);
        if (sc.Status == ServiceControllerStatus.Running) return;
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, timeout);
    }

    /// <summary>Stops a service. The SCM refuses if running dependents exist; callers stop dependents first.</summary>
    public static void Stop(string serviceName, TimeSpan timeout)
    {
        using var sc = new ServiceController(serviceName);
        if (sc.Status == ServiceControllerStatus.Stopped) return;
        if (!sc.CanStop) throw new InvalidOperationException($"'{serviceName}' does not accept stop requests.");
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, timeout);
    }

    /// <summary>Running services that depend on this one (they must stop first).</summary>
    public static IReadOnlyList<string> RunningDependents(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.DependentServices.Where(d => d.Status != ServiceControllerStatus.Stopped).Select(d => d.ServiceName).ToList();
        }
        catch (InvalidOperationException) { return []; }
    }
}
