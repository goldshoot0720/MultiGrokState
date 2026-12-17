using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MultiGrokStateGui.Models;

namespace MultiGrokStateGui.Services;

public sealed record LocalPaths(string GrokHome, string Archives, string GrokBinary);

/// <summary>Runs the CLI directly. No shell, terminal or text encoding heuristics.</summary>
public sealed class CliService : IDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    public async Task<string> RunCapturedAsync(string[] args, string? backupFile = null, string? deleteName = null)
    {
        var token = _shutdown.Token;
        token.ThrowIfCancellationRequested();
        var (command, script) = ResolveCommand(args[0]);
        var start = new ProcessStartInfo
        {
            FileName = command,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (script != null) start.ArgumentList.Add(script);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["GROK_NO_UPDATE_CHECK"] = "1";
        start.Environment["MULTIGROKSTATE_GUI"] = "1";
        start.Environment["NO_COLOR"] = "1";
        if (backupFile != null) start.Environment["MULTIGROKSTATE_ZIP_FILE"] = backupFile;
        if (deleteName != null) start.Environment["MULTIGROKSTATE_DELETE_NAME"] = deleteName;

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start MultiGrokState CLI.");
        using var stop = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { } // Already exited.
            catch (System.ComponentModel.Win32Exception) { }
        });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = (await stdout).Trim();
        var error = (await stderr).Trim();
        token.ThrowIfCancellationRequested();

        if (process.ExitCode != 0)
            throw new InvalidOperationException(error.Length > 0 ? error :
                output.Length > 0 ? output : $"MultiGrokState {args[0]} exited with code {process.ExitCode}.");
        return output;
    }

    private async Task<T> ReadAsync<T>(string command) =>
        JsonSerializer.Deserialize<T>(await RunCapturedAsync([command, "--json"]), JsonOpts)
            ?? throw new InvalidDataException($"Missing response from {command}.");

    public Task<List<AccountInfo>> GetAccountsAsync() => ReadAsync<List<AccountInfo>>("list");
    public Task<List<UsageInfo>> GetUsageAsync() => ReadAsync<List<UsageInfo>>("usage");
    public Task<LocalPaths> GetWhereAsync() => ReadAsync<LocalPaths>("where");

    private static (string command, string? script) ResolveCommand(string action)
    {
        var over = Environment.GetEnvironmentVariable("MULTIGROKSTATE_CLI");
        var node = OperatingSystem.IsWindows() ? "node.exe" : "node";
        var embedded = Path.Combine(AppContext.BaseDirectory, "..", "Resources", "cli", "bin", "multigrokstate.js");
        var bundled = OperatingSystem.IsMacOS() && File.Exists(embedded);
        if (bundled) node = Path.Combine(AppContext.BaseDirectory, "node");

        if (!string.IsNullOrWhiteSpace(over))
            return over.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ? (node, over) : (over, null);

        // Updates apply to the installed CLI. Never modify a signed application bundle.
        if (bundled && action != "update") return (node, embedded);
        if (!bundled)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                foreach (var name in new[] { "multigrokstate.js", "gs.js" })
                {
                    var candidate = Path.Combine(dir.FullName, "bin", name);
                    if (File.Exists(candidate)) return (node, candidate);
                }
            }
        }

        // Resolve npm links without starting a .cmd wrapper or the identically named GUI.
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in dirs)
        {
            if (OperatingSystem.IsWindows())
            {
                var script = Path.Combine(dir, "node_modules", "multi-grok-state", "bin", "multigrokstate.js");
                if (File.Exists(script)) return (node, script);
            }
            else
            {
                var candidate = Path.Combine(dir, "MultiGrokState");
                if (File.Exists(candidate) && candidate != Environment.ProcessPath) return (candidate, null);
            }
        }
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".multigrokstate", "bin", "multigrokstate.js");
        if (File.Exists(installed)) return (node, installed);
        throw new FileNotFoundException("Install the MultiGrokState CLI or set MULTIGROKSTATE_CLI to its location.");
    }
}
