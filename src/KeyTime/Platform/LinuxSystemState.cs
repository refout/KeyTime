using System.Diagnostics;
using KeyTime.Core;

namespace KeyTime.Platform;

/// <summary>
/// Linux session lock state via loginctl (systemd-logind). Polled at most once every 2 seconds.
/// Display on/off is treated as on unless logind reports the session locked.
/// </summary>
internal sealed class LinuxSystemState : ISystemStateProvider
{
    private readonly object _gate = new();
    private DateTime _lastCheck = DateTime.MinValue;
    private bool _lastLocked;

    public bool IsLocked()
    {
        if (!OperatingSystem.IsLinux()) return false;
        lock (_gate)
        {
            var now = DateTime.Now;
            if ((now - _lastCheck).TotalSeconds < 2.0) return _lastLocked;
            _lastCheck = now;
            _lastLocked = QueryLocked();
            return _lastLocked;
        }
    }

    public bool IsDisplayOn() => true;

    private static bool QueryLocked()
    {
        try
        {
            string session = Environment.GetEnvironmentVariable("XDG_SESSION_ID") is { Length: > 0 } id ? id : "self";
            var psi = new ProcessStartInfo("loginctl")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("show-session");
            psi.ArgumentList.Add(session);
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add("LockedHint");
            psi.ArgumentList.Add("--value");
            using var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(350))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return false;
            }
            string output = p.StandardOutput.ReadToEnd().Trim();
            return p.ExitCode == 0 && output.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}