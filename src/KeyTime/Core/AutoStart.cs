#if WINDOWS
using Microsoft.Win32;

namespace KeyTime.Core;

/// <summary>Per-user logon autostart via HKCU\...\Run (no administrator rights required).</summary>
public static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KeyTime";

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
#else
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace KeyTime.Core;

/// <summary>
/// Per-user login autostart on Unix-like systems:
/// macOS uses a LaunchAgent plist (~/Library/LaunchAgents), Linux uses an XDG autostart entry.
/// </summary>
public static class AutoStart
{
    private const string MacLabel = "com.keytime.daemon";
    private const string LinuxFileName = "keytime.desktop";

    [DllImport("libc")]
    private static extern uint getuid();

    private static bool IsMac => OperatingSystem.IsMacOS();

    private static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string EntryPath
    {
        get
        {
            if (IsMac)
            {
                return Path.Combine(UserProfile, "Library", "LaunchAgents", MacLabel + ".plist");
            }
            string configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
                ? xdg
                : Path.Combine(UserProfile, ".config");
            return Path.Combine(configHome, "autostart", LinuxFileName);
        }
    }

    public static bool IsEnabled() => File.Exists(EntryPath);

    public static string? GetCommand()
    {
        try
        {
            if (!File.Exists(EntryPath)) return null;
            if (IsMac)
            {
                string text = File.ReadAllText(EntryPath);
                var matches = System.Text.RegularExpressions.Regex.Matches(text, "<string>(.*?)</string>");
                if (matches.Count == 0) return null;
                var parts = new List<string>();
                // First <string> is the Label, then ProgramArguments entries.
                for (int i = 1; i < matches.Count; i++)
                {
                    string value = System.Net.WebUtility.HtmlDecode(matches[i].Groups[1].Value);
                    parts.Add(value.IndexOfAny([' ', '\t', '"']) >= 0 ? $"\"{value}\"" : value);
                }
                return parts.Count > 0 ? string.Join(' ', parts) : null;
            }
            else
            {
                foreach (string line in File.ReadAllLines(EntryPath))
                {
                    if (line.StartsWith("Exec=", StringComparison.Ordinal))
                    {
                        return line["Exec=".Length..].Trim();
                    }
                }
                return null;
            }
        }
        catch
        {
            return null;
        }
    }

    public static bool MatchesCurrentExe(string? dataDir)
    {
        string? cmd = GetCommand();
        if (string.IsNullOrWhiteSpace(cmd)) return false;
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        if (cmd.IndexOf(exe, StringComparison.Ordinal) < 0) return false;
        if (string.IsNullOrWhiteSpace(dataDir)) return cmd.IndexOf("--data-dir", StringComparison.Ordinal) < 0;
        return cmd.IndexOf(dataDir, StringComparison.Ordinal) >= 0;
    }

    public static void Enable(string? dataDir = null)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前程序路径。");
        var args = new List<string> { exe, "--daemon" };
        if (!string.IsNullOrWhiteSpace(dataDir))
        {
            args.Add("--data-dir");
            args.Add(dataDir);
        }

        string dir = Path.GetDirectoryName(EntryPath) ?? throw new InvalidOperationException("无法确定自启目录。");
        Directory.CreateDirectory(dir);

        if (IsMac)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">");
            sb.AppendLine("<plist version=\"1.0\">");
            sb.AppendLine("<dict>");
            sb.AppendLine("  <key>Label</key>");
            sb.AppendLine($"  <string>{EscapeXml(MacLabel)}</string>");
            sb.AppendLine("  <key>ProgramArguments</key>");
            sb.AppendLine("  <array>");
            foreach (string arg in args)
            {
                sb.AppendLine($"    <string>{EscapeXml(arg)}</string>");
            }
            sb.AppendLine("  </array>");
            sb.AppendLine("  <key>RunAtLoad</key>");
            sb.AppendLine("  <true/>");
            sb.AppendLine("  <key>ProcessType</key>");
            sb.AppendLine("  <string>Background</string>");
            sb.AppendLine("</dict>");
            sb.AppendLine("</plist>");
            File.WriteAllText(EntryPath, sb.ToString(), new UTF8Encoding(false));

            uint uid = getuid();
            RunQuiet("launchctl", ["bootout", $"gui/{uid}", EntryPath]);
            if (!RunQuiet("launchctl", ["bootstrap", $"gui/{uid}", EntryPath]))
            {
                RunQuiet("launchctl", ["load", "-w", EntryPath]);
            }
        }
        else
        {
            string exec = string.Join(' ', args.Select(QuoteDesktopExec));
            string content =
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=KeyTime\n" +
                $"Exec={exec}\n" +
                "Terminal=false\n" +
                "NoDisplay=true\n" +
                "X-GNOME-Autostart-enabled=true\n";
            File.WriteAllText(EntryPath, content, new UTF8Encoding(false));
        }
    }

    public static void Disable()
    {
        try
        {
            if (IsMac && File.Exists(EntryPath))
            {
                uint uid = getuid();
                RunQuiet("launchctl", ["bootout", $"gui/{uid}", EntryPath]);
            }
            if (File.Exists(EntryPath)) File.Delete(EntryPath);
        }
        catch
        {
            // Treat as already disabled.
        }
    }

    private static bool RunQuiet(string fileName, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args) psi.ArgumentList.Add(arg);
            using var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(2500))
            {
                try { p.Kill(); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string EscapeXml(string value)
        => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");

    private static string QuoteDesktopExec(string value)
    {
        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '"', '\'', '\\', '(', ')', ';', '$', '`', '&', '|', '<', '>', '*', '?', '[', ']', '#', '~', '%', '=']) < 0)
            return value;
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (char c in value)
        {
            if (c is '"' or '\\' or '$' or '`') sb.Append('\\');
            sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }
}
#endif