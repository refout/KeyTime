using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyMouseStats.Core;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(DailyStats))]
internal sealed partial class StatsJsonContext : JsonSerializerContext
{
}

public sealed class StatsLoadResult
{
    public required DailyStats Stats { get; init; }
    public required bool Exists { get; init; }
    public DateTime? LastWriteTime { get; init; }
    public string? Error { get; init; }
}

public static class StatsStore
{
    public static StatsLoadResult Load(AppPaths paths, string date)
    {
        string path = paths.FileForDate(date);
        if (!File.Exists(path))
        {
            return new StatsLoadResult
            {
                Stats = new DailyStats { Date = date },
                Exists = false,
            };
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            var stats = JsonSerializer.Deserialize(json, StatsJsonContext.Default.DailyStats)
                        ?? new DailyStats { Date = date };
            stats.Normalize(date);
            var mtime = File.GetLastWriteTime(path);
            return new StatsLoadResult { Stats = stats, Exists = true, LastWriteTime = mtime };
        }
        catch (Exception ex)
        {
            return new StatsLoadResult
            {
                Stats = new DailyStats { Date = date },
                Exists = true,
                LastWriteTime = SafeMtime(path),
                Error = ex.Message,
            };
        }
    }

    public static byte[] Serialize(DailyStats stats)
        => JsonSerializer.SerializeToUtf8Bytes(stats, StatsJsonContext.Default.DailyStats);

    public static void SaveAtomic(AppPaths paths, DailyStats stats)
    {
        Directory.CreateDirectory(paths.DataDir);
        string path = paths.FileForDate(stats.Date);
        string tmp = Path.Combine(paths.TempDir, $"stats-{stats.Date}-{Environment.ProcessId}.tmp");
        byte[] bytes = Serialize(stats);
        try
        {
            Directory.CreateDirectory(paths.TempDir);
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }
    }

    private static DateTime? SafeMtime(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTime(path) : null;
        }
        catch
        {
            return null;
        }
    }
}