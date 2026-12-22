using System.Globalization;

namespace KeyTime.Core;

/// <summary>Resolves data locations. Default roots:
/// Windows %LOCALAPPDATA%\KeyTime; macOS ~/Library/Application Support/KeyTime;
/// Linux $XDG_DATA_HOME/KeyTime or ~/.local/share/KeyTime.</summary>
public sealed class AppPaths
{
    public string Home { get; }
    public string DataDir => Path.Combine(Home, "data");
    public string ExportDir => Path.Combine(Home, "exports");
    public string LogFile => Path.Combine(Home, "daemon.log");
    public string TempDir => Path.Combine(Home, "tmp");

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public AppPaths(string? homeOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(homeOverride))
        {
            Home = Path.GetFullPath(homeOverride);
        }
        else
        {
            var env = Environment.GetEnvironmentVariable("KEYTIME_HOME");
            Home = !string.IsNullOrWhiteSpace(env)
                ? Path.GetFullPath(env)
                : Path.GetFullPath(DefaultHomePath);
        }
    }

    public string FileForDate(string date) => Path.Combine(DataDir, date + ".json");
    public string TodayFile => FileForDate(TodayString());

    public static string DefaultHomePath
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyTime");
            }

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(profile, "Library", "Application Support", "KeyTime");
            }

            string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } value
                ? value
                : Path.Combine(profile, ".local", "share");
            return Path.Combine(xdg, "KeyTime");
        }
    }

    public bool UsesDefaultHome => string.Equals(
        Path.TrimEndingDirectorySeparator(Home),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(DefaultHomePath)),
        PathComparison);

    public static string TodayString() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ExportDir);
        Directory.CreateDirectory(TempDir);
    }
}