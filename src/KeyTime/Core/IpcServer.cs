using System.IO.Pipes;
using System.Text;

namespace KeyTime.Core;

/// <summary>
/// Line-based IPC server shared by Windows and Unix daemon hosts.
/// A single server stream is reused across client connections (Disconnect + WaitForConnection)
/// so back-to-back CLI calls (e.g. --stop's STATUS then SHUTDOWN) cannot race with socket
/// teardown/recreation.
/// </summary>
internal sealed class IpcServer
{
    private readonly string _pipeName;
    private readonly Func<string, string> _handler;
    private readonly Action _onShutdown;
    private readonly Action<string>? _log;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public IpcServer(string pipeName, Func<string, string> handler, Action onShutdown, Action<string>? log = null)
    {
        _pipeName = pipeName;
        _handler = handler;
        _onShutdown = onShutdown;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "KeyTime IPC" };
    }

    public void Start() => _thread.Start();

    public void Stop()
    {
        _stopping = true;
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            client.Connect(80);
        }
        catch
        {
            // Wakes WaitForConnection if it happened to be listening.
        }
    }

    private static NamedPipeServerStream CreateServer(string pipeName)
    {
        try
        {
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.CurrentUserOnly);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or UnauthorizedAccessException or IOException)
        {
            // CurrentUserOnly is not available on every Unix configuration.
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.None);
        }
    }

    private void Run()
    {
        while (!_stopping)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServer(_pipeName);
                while (!_stopping)
                {
                    server.WaitForConnection();
                    _log?.Invoke("ipc: connected");
                    if (_stopping) break;

                    HandleClient(server);
                    if (_stopping) break;

                    try
                    {
                        server.Disconnect();
                    }
                    catch (Exception ex)
                    {
                        _log?.Invoke("ipc: disconnect error " + ex.GetType().Name + ": " + ex.Message);
                        break; // Recreate the server stream on the next outer loop iteration.
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_stopping)
                {
                    _log?.Invoke("ipc: loop error " + ex.GetType().Name + ": " + ex.Message);
                    Thread.Sleep(100);
                }
            }
            finally
            {
                try { server?.Dispose(); } catch { }
            }
        }
    }

    private void HandleClient(NamedPipeServerStream server)
    {
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

        while (server.IsConnected && !_stopping)
        {
            string? line = reader.ReadLine();
            if (line == null)
            {
                _log?.Invoke("ipc: client disconnected");
                break;
            }
            _log?.Invoke("ipc: command " + line.Trim());

            string response;
            try
            {
                response = _handler(line);
            }
            catch (Exception ex)
            {
                response = "ERR=" + ex.Message.Replace('\n', ' ').Replace('\r', ' ');
            }

            foreach (string part in response.Split('\n'))
            {
                writer.WriteLine(part.TrimEnd('\r'));
            }
            writer.WriteLine("END");
            writer.Flush();

            if (line.Trim().Equals("SHUTDOWN", StringComparison.OrdinalIgnoreCase))
            {
                _stopping = true;
                _onShutdown();
                break;
            }
        }
    }
}