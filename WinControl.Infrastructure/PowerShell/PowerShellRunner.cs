using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace WinControl.Infrastructure.PowerShell;

public sealed record PowerShellResult(int ExitCode, string StdOut, string StdErr, TimeSpan Duration)
{
    public bool Success => ExitCode == 0;
}

/// <summary>
/// Runs Windows PowerShell 5.1 (present on every Windows 10/11 install) out of process.
/// Out-of-process keeps the app free of the PowerShell SDK and isolates crashes and hangs.
/// Scripts are passed via -EncodedCommand, so no quoting/injection issues with arguments.
/// </summary>
public sealed class PowerShellRunner(ILogger<PowerShellRunner> logger)
{
    private static readonly string PowerShellPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");

    public async Task<PowerShellResult> RunAsync(string script, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        // Force UTF-8 output so non-ASCII display names survive.
        var wrapped = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $ProgressPreference = 'SilentlyContinue'; " + script;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));

        var psi = new ProcessStartInfo(PowerShellPath)
        {
            ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        var sw = Stopwatch.StartNew();
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start powershell.exe");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException($"PowerShell script timed out after {sw.Elapsed.TotalSeconds:0}s");
        }

        var result = new PowerShellResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), sw.Elapsed);
        logger.LogDebug("PowerShell exited {Code} in {Ms} ms", result.ExitCode, sw.ElapsedMilliseconds);
        return result;
    }

    /// <summary>Runs a script whose pipeline output is converted to JSON. Always returns an array.</summary>
    public async Task<JsonElement[]> RunJsonAsync(string script, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync($"@({script}) | ConvertTo-Json -Depth 4 -Compress", timeout, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException($"PowerShell failed ({result.ExitCode}): {result.StdErr.Trim()}");

        var text = result.StdOut.Trim();
        if (text.Length == 0)
            return [];

        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray()
            : [doc.RootElement.Clone()];
    }
}
