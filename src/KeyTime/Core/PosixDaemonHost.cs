#if !WINDOWS
using System.Globalization;
using System.Runtime.InteropServices;
using KeyTime.Platform;

namespace KeyTime.Core;

/// <summary>
/// Background collector for macOS and Linux. Platform input sources push normalized events
/// into the shared CollectorEngine; this host only runs the timer loop, IPC server and signals.
/// </summary>
public sealed class PosixDaemonHost
{
    private readonly AppPaths _paths;
    private CollectorEngine? _engine;
    private readonly ManualResetEventSlim _stopEvent = new(false);
    private int _shutdownRequested;
    private int _flushRequested;
    private volatile bool _stopping;
    private DateTime _lastFlushError = DateTime.MinValue;

    public PosixDaemonHost(AppPaths paths)
    {
        _paths = paths;
    }

    public int Run()
    {
        _paths.EnsureDirectories();

        using var mutex = new Mutex(initiallyOwned: true, name: Ipc.MutexNameFor(_paths), out bool createdNew);
        if (!createdNew)
        {
            return 0; // A collector is already running for this data directory.
        }

        string platform = OperatingSystem.IsMacOS() ? "macos" : "linux";
        DaemonLog.Write(_paths, $"daemon starting pid={Environment.ProcessId} home={_paths.Home} platform={platform}");

        var engine = new CollectorEngine(_paths);
        _engine = engine;
        IInputSource input = OperatingSystem.IsMacOS() ? new MacInputSource() : new LinuxInputSource();
        ISystemStateProvider state = OperatingSystem.IsMacOS() ? new MacSystemState() : new LinuxSystemState();
        IpcServer? ipc = null;

        PosixSignalRegistration? sigterm = null;
        PosixSignalRegistration? sigint = null;
        PosixSignalRegistration? sighup = null;

        try
        {
            bool inputStarted = false;
            try
            {
                inputStarted = input.Start(
                    ev => engine.ApplyInput(ev),
                    message => DaemonLog.Write(_paths, message));
            }
            catch (Exception ex)
            {
                DaemonLog.Write(_paths, "input backend error: " + ex.Message);
            }

            if (!inputStarted)
            {
                DaemonLog.Write(_paths, "input capture disabled: " + input.Status + " (timer/CLI still work; see configuration notes for permissions)");
            }

            try
            {
                sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; RequestShutdown(); });
                sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; RequestShutdown(); });
                // Keep running if the launching terminal closes.
                sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, ctx => { ctx.Cancel = true; });
            }
            catch
            {
                // Signal registration is best-effort (not available on every runtime host).
            }

            ipc = new IpcServer(Ipc.PipeNameFor(_paths), HandleIpcCommand, RequestShutdown, message => DaemonLog.Write(_paths, message));
            ipc.Start();

            while (!_stopping)
            {
                _stopEvent.Wait(200);
                if (_stopping) break;

                var now = DateTime.Now;
                bool paused = !engine.TestForceUnlocked && state.IsLocked();
                bool displayOn = engine.TestForceUnlocked || state.IsDisplayOn();
                engine.Advance(now, paused, displayOn);

                if (Interlocked.Exchange(ref _flushRequested, 0) != 0 || engine.NeedsFlush(now))
                {
                    try
                    {
                        engine.Flush(now);
                        _lastFlushError = DateTime.MinValue;
                    }
                    catch (Exception ex)
                    {
                        if ((now - _lastFlushError).TotalSeconds >= 30.0)
                        {
                            DaemonLog.Write(_paths, "flush failed: " + ex.Message);
                            _lastFlushError = now;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            DaemonLog.Write(_paths, "fatal: " + ex);
            return 4;
        }
        finally
        {
            _stopping = true;
            DaemonLog.Write(_paths, "daemon stopping");
            try { input.Dispose(); } catch { }
            try { engine.FlushIfNeeded(); } catch (Exception ex) { DaemonLog.Write(_paths, "final flush failed: " + ex.Message); }
            DaemonLog.Write(_paths, "daemon stopped");
            try { mutex.ReleaseMutex(); } catch { }
            // Keep signal registrations and the background IPC thread alive only until exit;
            // the process terminates immediately after returning from Run.
        }

        GC.KeepAlive(sigterm);
        GC.KeepAlive(sigint);
        GC.KeepAlive(sighup);
        GC.KeepAlive(ipc);
        return 0;
    }

    private void RequestShutdown()
    {
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0) return;
        DaemonLog.Write(_paths, "shutdown requested");
        _stopping = true;
        _stopEvent.Set();
    }

    private string HandleIpcCommand(string raw)
    {
        string command = raw.Trim().ToUpperInvariant();
        if (command.Length == 0) return "ERR=empty";

        if (command == "PING") return "PONG";
        if (command == "STATUS") return _engine!.BuildStatus();
        if (command == "FLUSH")
        {
            Interlocked.Exchange(ref _flushRequested, 1);
            return "OK";
        }
        if (command == "SHUTDOWN") 
        {
            DaemonLog.Write(_paths, "ipc: shutdown command received");
            return "OK";
        }

        if (command.StartsWith("SIMULATE", StringComparison.Ordinal))
        {
            if (!_engine!.TestApi) return "ERR=unknown command";
            return HandleSimulate(raw);
        }

        return "ERR=unknown command";
    }

    private string HandleSimulate(string raw)
    {
        var engine = _engine!;
        string[] parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return "ERR=usage: SIMULATE KEY|MOUSE|WHEEL ...";

        string kind = parts[1].ToUpperInvariant();
        int count = 1;
        if (parts.Length >= 4 && kind != "WHEEL")
        {
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1 || count > 10000)
                return "ERR=invalid count";
        }

        if (kind == "KEY")
        {
            if (!uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint vk) || vk > 0xFF)
                return "ERR=invalid vk";
            string key = KeyNames.FromVirtualKey(vk, 0, 0);
            engine.SimulateKey(key, count);
            return "OK";
        }

        if (kind == "MOUSE")
        {
            string button = parts[2].ToLowerInvariant() switch
            {
                "left" => "Left",
                "right" => "Right",
                "middle" => "Middle",
                "x1" => "X1",
                "x2" => "X2",
                _ => "",
            };
            if (button.Length == 0) return "ERR=invalid mouse button";
            engine.SimulateMouseButton(button, count);
            return "OK";
        }

        if (kind == "WHEEL")
        {
            if (parts.Length < 4) return "ERR=usage: SIMULATE WHEEL v|h <delta> [count]";
            string axis = parts[2].ToLowerInvariant();
            if (axis != "v" && axis != "h") return "ERR=axis must be v or h";
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int delta) || delta == 0 || Math.Abs(delta) > 12000)
                return "ERR=invalid delta";
            if (parts.Length >= 5 && (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1 || count > 10000))
                return "ERR=invalid count";
            engine.SimulateWheel(axis == "h", delta, count);
            return "OK";
        }

        return "ERR=unknown simulate kind";
    }
}
#endif