namespace KeyTime.Core;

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