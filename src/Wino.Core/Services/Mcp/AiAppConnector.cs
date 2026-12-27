#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace Wino.Core.Services.Mcp;

/// <summary>
/// Adds Wino to the AI apps on this computer. Each method returns false when the app is not here or refused, and leaves
/// the user's other servers alone.
/// </summary>
internal static partial class AiAppConnector
{
    private const string ServerName = "wino";
    private const UnixFileMode OtherUsers = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);
    private static readonly ILogger Logger = Log.ForContext(typeof(AiAppConnector));

    // The Store package of Claude Desktop does not register .mcpb files, so opening the file with its default app fails.
    // Claude Desktop does take the file as an argument.
    private static readonly string[] ClaudeDesktopPackages = ["AnthropicPBC.Claude_fnn82j28hfe8t", "Claude_pzs8sxrjxfjjc"];

    /// <summary>
    /// True in the macOS App Sandbox. The user's home folder is then the app's own container, and a started program is in
    /// the sandbox too, so the settings of another app are out of reach even when a command reports success.
    /// </summary>
    internal static bool IsSandboxed { get; } = OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("APP_SANDBOX_CONTAINER_ID") is { Length: > 0 };

    /// <summary>Opens the extension file in Claude Desktop, which then asks the user to install it.</summary>
    public static async Task<bool> OpenInClaudeDesktopAsync(string extensionFile)
    {
        // "open" itself reports with its exit code that there is no such app.
        if (OperatingSystem.IsMacOS())
            return await RunAsync("/usr/bin/open", ["-a", "Claude", extensionFile]).ConfigureAwait(false);
        if (OperatingSystem.IsLinux())
            return FindOnPath("claude-desktop") is { } program && Start(new ProcessStartInfo(program) { ArgumentList = { extensionFile } });
        if (!OperatingSystem.IsWindows())
            return false;

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var package in ClaudeDesktopPackages.Where(package => Directory.Exists(Path.Combine(local, "Packages", package))))
        {
            if (Start(new ProcessStartInfo($"shell:AppsFolder\\{package}!Claude") { UseShellExecute = true, Arguments = $"\"{extensionFile}\"" }))
                return true;
        }

        var desktop = Path.Combine(local, "AnthropicClaude", "claude.exe");
        return File.Exists(desktop) && Start(new ProcessStartInfo(desktop) { ArgumentList = { extensionFile } });
    }

    /// <summary>Lets Claude Code change its own settings, because it writes that file all the time.</summary>
    public static async Task<bool> AddToClaudeCodeAsync(string endpoint, string key)
    {
        if (IsSandboxed || FindClaudeCode() is not { } command)
            return false;

        await RunAsync(command, ["mcp", "remove", "--scope", "user", ServerName]).ConfigureAwait(false);
        return await RunAsync(command, ["mcp", "add", "--transport", "http", "--scope", "user", ServerName, endpoint, "--header", $"Authorization: Bearer {key}"]).ConfigureAwait(false);
    }

    /// <summary>ChatGPT desktop and Codex share one settings file.</summary>
    public static async Task<bool> AddToCodexAsync(string endpoint, string key)
    {
        var folder = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        if (IsSandboxed || !Directory.Exists(folder))
            return false;

        var path = Path.Combine(folder, "config.toml");
        var temporary = path + ".wino";
        try
        {
            var current = File.Exists(path) ? await File.ReadAllTextAsync(path).ConfigureAwait(false) : string.Empty;
            if (AddCodexServer(current, endpoint, key) is not { } changed)
                return false;

            await File.WriteAllTextAsync(temporary, changed, new UTF8Encoding(false)).ConfigureAwait(false);
            // The new file takes the place of the old one, and it holds the key.
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temporary, File.Exists(path) ? File.GetUnixFileMode(path) & ~OtherUsers : UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning(ex, "The Codex settings could not be changed.");
            TryDelete(temporary);
            return false;
        }
    }

    private static string CreateCodexServer(string endpoint, string key, string newLine = "\n")
        => $"[mcp_servers.{ServerName}]{newLine}url = \"{endpoint}\"{newLine}http_headers = {{ Authorization = \"Bearer {key}\" }}{newLine}";

    /// <summary>Null when the file writes its servers in a form that a new table would break.</summary>
    private static string? AddCodexServer(string settings, string endpoint, string key)
    {
        if (InlineServers().IsMatch(settings))
            return null;

        var newLine = settings.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var kept = new List<string>();
        var isOldServer = false;
        foreach (var line in settings.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith('['))
                isOldServer = WinoTable().IsMatch(line);
            if (!isOldServer)
                kept.Add(line);
        }

        var rest = string.Join(newLine, kept).TrimEnd();
        return (rest.Length == 0 ? string.Empty : rest + newLine + newLine) + CreateCodexServer(endpoint, key, newLine);
    }

    private static string? FindClaudeCode()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = PathFolders().Append(Path.Combine(home, ".local", "bin"));
        string[] names;
        if (OperatingSystem.IsWindows())
        {
            folders = folders.Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            names = ["claude.exe", "claude.cmd"];
        }
        else
        {
            folders = folders.Append("/opt/homebrew/bin").Append("/usr/local/bin");
            names = ["claude"];
        }

        return folders.Where(Path.IsPathFullyQualified).SelectMany(folder => names.Select(name => Path.Combine(folder, name))).FirstOrDefault(File.Exists);
    }

    private static string? FindOnPath(string program)
        => PathFolders().Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, program)).FirstOrDefault(File.Exists);

    private static string[] PathFolders()
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<bool> RunAsync(string command, string[] arguments)
    {
        // The output can repeat the key, so it is read and never logged.
        var start = new ProcessStartInfo(command, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return false;

            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(CommandTimeout);
            try
            {
                await Task.WhenAll(
                    process.StandardOutput.ReadToEndAsync(timeout.Token),
                    process.StandardError.ReadToEndAsync(timeout.Token),
                    process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Logger.Warning("{Program} did not answer in time.", Path.GetFileName(command));
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Logger.Warning(ex, "{Program} could not be started.", Path.GetFileName(command));
            return false;
        }
    }

    private static bool Start(ProcessStartInfo start)
    {
        try
        {
            using var process = Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            Logger.Warning(ex, "Claude Desktop could not be started.");
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning(ex, "A temporary settings file is left over.");
        }
    }

    [GeneratedRegex(@"^\s*mcp_servers\s*(=|\.\s*[""']?wino\b)", RegexOptions.Multiline)]
    private static partial Regex InlineServers();

    [GeneratedRegex(@"^\s*\[\s*mcp_servers\s*\.\s*[""']?wino[""']?\s*[.\]]")]
    private static partial Regex WinoTable();
}
