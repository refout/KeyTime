using System.Globalization;

namespace KeyMouseStats.Core;

/// <summary>Resolves data locations. The default root is %LOCALAPPDATA%\KeyMouseStats.</summary>
public sealed class AppPaths
{
    public string Home { get; }
    public string DataDir => Path.Combine(Home, "data");
    public string ExportDir => Path.Combine(Home, "exports");
    public string LogFile => Path.Combine(Home, "daemon.log");
    public string TempDir => Path.Combine(Home, "tmp");

    public AppPaths(string? homeOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(homeOverride))
        {
            Home = Path.GetFullPath(homeOverride);
        }
        else
        {
            var env = Environment.GetEnvironmentVariable("KEYMOUSE_STATS_HOME");
            Home = !string.IsNullOrWhiteSpace(env)
                ? Path.GetFullPath(env)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyMouseStats");
        }
    }

    public string FileForDate(string date) => Path.Combine(DataDir, date + ".json");
    public string TodayFile => FileForDate(TodayString());

    public static string DefaultHomePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyMouseStats");

    public bool UsesDefaultHome => string.Equals(
        Path.TrimEndingDirectorySeparator(Home),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(DefaultHomePath)),
        StringComparison.OrdinalIgnoreCase);

    public static string TodayString() => DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ExportDir);
        Directory.CreateDirectory(TempDir);
    }
}