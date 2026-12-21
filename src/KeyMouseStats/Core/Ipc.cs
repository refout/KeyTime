using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace KeyMouseStats.Core;

public sealed class DaemonStatus
{
    public bool Running { get; init; }
    public int Pid { get; init; }
    public string Today { get; init; } = "";
    public KeepAwakeInfo KeepAwake { get; init; }
    public string? Error { get; init; }
}

/// <summary>Tiny line-based control protocol over a per-user named pipe.</summary>
public static class Ipc
{
    public const string PipeName = "KeyMouseStats.Control.v1";
    public const string MutexName = @"Local\KeyMouseStats.Daemon.v1";
    private const string EndMarker = "END";

    /// <summary>Non-default data directories get their own IPC channel so multiple instances can coexist.</summary>
    public static string PipeNameFor(AppPaths paths) => PipeName + ChannelSuffix(paths);

    public static string MutexNameFor(AppPaths paths) => MutexName + ChannelSuffix(paths);

    private static string ChannelSuffix(AppPaths paths)
    {
        if (paths.UsesDefaultHome) return "";
        uint hash = 2166136261;
        foreach (char c in paths.Home.ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619;
        }
        return "." + hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    public static string? Send(string command, AppPaths paths, int timeoutMs = 600)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeNameFor(paths), PipeDirection.InOut, PipeOptions.None);
            client.Connect(timeoutMs);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            writer.WriteLine(command);

            var sb = new StringBuilder();
            while (true)
            {
                string? line = reader.ReadLine();
                if (line == null) break;
                if (line == EndMarker) break;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(line);
            }
            return sb.ToString();
        }
        catch
        {
            return null;
        }
    }

    public static DaemonStatus? GetStatus(AppPaths paths, int timeoutMs = 400)
    {
        string? raw = Send("STATUS", paths, timeoutMs);
        if (string.IsNullOrEmpty(raw)) return null;

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in raw.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }

        if (!map.TryGetValue("RUNNING", out var running) || running != "1") return null;

        int pid = 0;
        int mode = KeepAwakeMode.Off;
        int remaining = 0;
        int.TryParse(map.GetValueOrDefault("PID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);
        int.TryParse(map.GetValueOrDefault("KEEP_AWAKE_MODE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out mode);
        int.TryParse(map.GetValueOrDefault("KEEP_AWAKE_REMAINING"), NumberStyles.Integer, CultureInfo.InvariantCulture, out remaining);

        return new DaemonStatus
        {
            Running = true,
            Pid = pid,
            Today = map.GetValueOrDefault("TODAY", ""),
            KeepAwake = BuildInfo(mode, remaining, map.GetValueOrDefault("KEEP_AWAKE_NEXT_MODE"), map.GetValueOrDefault("KEEP_AWAKE_NEXT_SECONDS")),
            Error = map.GetValueOrDefault("ERROR"),
        };
    }

    private static KeepAwakeInfo BuildInfo(int mode, int remaining, string? nextModeText, string? nextSecText)
    {
        int nextMode = KeepAwakeMode.Off;
        int nextSec = 0;
        int.TryParse(nextModeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out nextMode);
        int.TryParse(nextSecText, NumberStyles.Integer, CultureInfo.InvariantCulture, out nextSec);
        return new KeepAwakeInfo(mode, Math.Max(0, remaining), nextMode, nextSec);
    }

    public static bool IsDaemonRunning(AppPaths paths, int timeoutMs = 250) => GetStatus(paths, timeoutMs) != null;

    public static bool StopDaemon(AppPaths paths, int waitMs = 3000)
    {
        // The OK response may race with process teardown; treat actual process exit as success.
        Send("SHUTDOWN", paths, 800);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < waitMs)
        {
            if (!IsDaemonRunning(paths, 120)) return true;
            Thread.Sleep(100);
        }
        return false;
    }

    public static bool TryStartDaemon(AppPaths paths, bool wait = true)
    {
        if (IsDaemonRunning(paths, 200)) return true;

        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;

        string arguments = "--daemon";
        if (!paths.UsesDefaultHome)
        {
            arguments += " --data-dir " + Interop.DetachedProcess.QuoteArgument(paths.Home);
        }

        if (!Interop.DetachedProcess.Start(exe, arguments, AppContext.BaseDirectory))
        {
            return false;
        }

        if (!wait) return true;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 4000)
        {
            Thread.Sleep(120);
            if (IsDaemonRunning(paths, 200)) return true;
        }
        return false;
    }
}