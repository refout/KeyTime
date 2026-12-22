using System.IO.Pipes;
using System.Text;

namespace KeyTime.Core;

/// <summary>Single-threaded line-based IPC server shared by Windows and Unix daemon hosts.</summary>
internal sealed class IpcServer
{
    private readonly string _pipeName;
    private readonly Func<string, string> _handler;
    private readonly Action _onShutdown;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public IpcServer(string pipeName, Func<string, string> handler, Action onShutdown)
    {
        _pipeName = pipeName;
        _handler = handler;
        _onShutdown = onShutdown;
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
                server.WaitForConnection();
                if (_stopping) break;

                using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

                while (server.IsConnected && !_stopping)
                {
                    string? line = reader.ReadLine();
                    if (line == null) break;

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
            catch
            {
                if (!_stopping) Thread.Sleep(100);
            }
            finally
            {
                try { server?.Dispose(); } catch { }
            }
        }
    }
}