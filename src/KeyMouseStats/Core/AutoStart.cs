using Microsoft.Win32;

namespace KeyMouseStats.Core;

/// <summary>Per-user logon autostart via HKCU\...\Run (no administrator rights required).</summary>
public static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KeyMouseStats";

    public static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsEnabled() => !string.IsNullOrWhiteSpace(GetCommand());

    public static bool MatchesCurrentExe(string? dataDir)
    {
        string? cmd = GetCommand();
        if (string.IsNullOrWhiteSpace(cmd)) return false;
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        if (cmd.IndexOf(exe, StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (string.IsNullOrWhiteSpace(dataDir)) return cmd.IndexOf("--data-dir", StringComparison.OrdinalIgnoreCase) < 0;
        return cmd.IndexOf(dataDir, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static void Enable(string? dataDir = null)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前程序路径。");
        string command = $"\"{exe}\" --daemon";
        if (!string.IsNullOrWhiteSpace(dataDir))
        {
            command += $" --data-dir \"{dataDir}\"";
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                        ?? throw new InvalidOperationException("无法打开开机自启注册表项。");
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    public static void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Treat as already disabled.
        }
    }
}

public static class DaemonLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    public static void Write(AppPaths paths, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(paths.Home);
                var info = new FileInfo(paths.LogFile);
                if (info.Exists && info.Length > MaxBytes)
                {
                    string old = paths.LogFile + ".old";
                    File.Move(paths.LogFile, old, overwrite: true);
                }
                File.AppendAllText(paths.LogFile,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the collector down.
        }
    }
}