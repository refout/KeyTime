using System.Globalization;
using System.Text;
using KeyMouseStats.Core;
using KeyMouseStats.Platform;
using KeyMouseStats.Tui;

namespace KeyMouseStats;

internal static class Program
{
    private const string Version = "1.0.0";

    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            try
            {
                ConsoleBridge.EnsureConsole(allocateIfMissing: true);
                Console.Error.WriteLine("KeyMouseStats 出错: " + ex.Message);
            }
            catch
            {
                // Nothing more we can do.
            }
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        string? dataDir = null;
        string? mode = null;
        string? keepAwakeArg = null;
        string exportFormat = "csv";
        string? outPath = null;
        DateOnly? date = null;
        bool once = false;
        bool noColor = false;
        int? width = null;
        int? height = null;
        int initialView = 0;
        int initialPage = 0;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string NextValue(string name)
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"{name} 需要一个参数。");
                return args[++i];
            }

            switch (arg)
            {
                case "--daemon":
                    SetMode(ref mode, "daemon");
                    break;
                case "--tui":
                    SetMode(ref mode, "tui");
                    break;
                case "--once":
                case "--snapshot":
                    once = true;
                    break;
                case "--no-color":
                    noColor = true;
                    break;
                case "--status":
                    SetMode(ref mode, "status");
                    break;
                case "--stop":
                    SetMode(ref mode, "stop");
                    break;
                case "--install-autostart":
                    SetMode(ref mode, "install-autostart");
                    break;
                case "--uninstall-autostart":
                    SetMode(ref mode, "uninstall-autostart");
                    break;
                case "--autostart-status":
                    SetMode(ref mode, "autostart-status");
                    break;
                case "--where":
                    SetMode(ref mode, "where");
                    break;
                case "--keep-awake":
                    SetMode(ref mode, "keep-awake");
                    keepAwakeArg = NextValue(arg);
                    break;
                case "--export":
                    SetMode(ref mode, "export");
                    break;
                case "--format":
                    exportFormat = NextValue(arg).ToLowerInvariant();
                    break;
                case "--out":
                case "-o":
                    outPath = NextValue(arg);
                    break;
                case "--date":
                {
                    string value = NextValue(arg);
                    if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                        throw new ArgumentException("--date 需要 yyyy-MM-dd 格式，例如 2026-12-22。");
                    date = parsed;
                    break;
                }
                case "--width":
                    width = ParseInt(NextValue(arg), arg, 20, 240);
                    break;
                case "--height":
                    height = ParseInt(NextValue(arg), arg, 10, 80);
                    break;
                case "--view":
                {
                    string value = NextValue(arg).ToLowerInvariant();
                    initialView = value switch
                    {
                        "overview" or "dashboard" or "0" => 0,
                        "keyboard" or "keys" or "1" => 1,
                        _ => throw new ArgumentException("--view 仅支持 overview 或 keyboard。"),
                    };
                    break;
                }
                case "--page":
                    initialPage = ParseInt(NextValue(arg), arg, 1, 10000) - 1;
                    break;
                case "--data-dir":
                    dataDir = NextValue(arg);
                    break;
                case "--help":
                case "-h":
                case "/?":
                    SetMode(ref mode, "help");
                    break;
                case "--version":
                case "-v":
                case "-V":
                    SetMode(ref mode, "version");
                    break;
                default:
                    if (arg.StartsWith("--data-dir=", StringComparison.Ordinal))
                    {
                        dataDir = arg["--data-dir=".Length..];
                    }
                    else if (mode == "export" && (arg.Equals("csv", StringComparison.OrdinalIgnoreCase) || arg.Equals("json", StringComparison.OrdinalIgnoreCase)))
                    {
                        exportFormat = arg.ToLowerInvariant();
                    }
                    else
                    {
                        throw new ArgumentException("未知参数: " + arg);
                    }
                    break;
            }
        }

        mode ??= "tui";

        if (mode == "daemon")
        {
            // No console attach/allocation: the daemon is a windowless WinExe process.
            var daemonPaths = new AppPaths(dataDir);
            return new DaemonHost(daemonPaths).Run();
        }

        ConsoleBridge.EnsureConsole(allocateIfMissing: true);
        var paths = new AppPaths(dataDir);

        switch (mode)
        {
            case "tui":
                return TuiApp.Run(paths, date, once, noColor, width, height, initialView, initialPage);
            case "version":
                Console.Out.WriteLine($"KeyMouseStats {Version}");
                return 0;
            case "help":
                PrintHelp();
                return 0;
            case "status":
                return PrintStatus(paths, date);
            case "stop":
                return StopDaemon(paths);
            case "install-autostart":
                return InstallAutoStart(paths);
            case "uninstall-autostart":
                AutoStart.Disable();
                Console.Out.WriteLine("开机自启：已关闭。");
                Console.Out.WriteLine("提示：已运行的后台采集不会自动退出；如需停止请运行 KeyMouseStats.exe --stop。");
                return 0;
            case "autostart-status":
                PrintAutoStart();
                return 0;
            case "keep-awake":
                return SetKeepAwake(paths, keepAwakeArg ?? "");
            case "export":
                return ExportData(paths, date ?? DateOnly.FromDateTime(DateTime.Now), exportFormat, outPath);
            case "where":
                return PrintWhere(paths);
            default:
                Console.Error.WriteLine("未知命令: " + mode);
                return 2;
        }
    }

    private static void SetMode(ref string? mode, string newMode)
    {
        if (mode != null && mode != newMode)
            throw new ArgumentException($"参数冲突: --{mode} 与 --{newMode} 不能同时使用。");
        mode = newMode;
    }

    private static int ParseInt(string text, string name, int min, int max)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new ArgumentException($"{name} 需要 {min}–{max} 之间的整数。");
        return value;
    }

    private static int PrintStatus(AppPaths paths, DateOnly? requestedDate)
    {
        DateOnly date = requestedDate ?? DateOnly.FromDateTime(DateTime.Now);
        string dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var status = Ipc.GetStatus(paths, 350);
        var load = StatsStore.Load(paths, dateText);
        var stats = load.Stats;

        Console.Out.WriteLine($"KeyMouseStats {Version}");
        Console.Out.WriteLine(status != null
            ? $"后台采集：运行中（PID {status.Pid}）"
            : "后台采集：未运行");
        PrintAutoStartCore();
        Console.Out.WriteLine($"数据目录：{paths.Home}");
        if (status != null)
        {
            var ka = status.KeepAwake;
            string kaText = ka.Mode switch
            {
                KeepAwakeMode.Timed => $"限时（剩余 {StatsText.Clock(ka.RemainingSeconds)}）",
                KeepAwakeMode.On => "常开",
                _ => "关闭",
            };
            Console.Out.WriteLine($"屏幕常亮：{kaText}");
        }
        else
        {
            Console.Out.WriteLine("屏幕常亮：后台未运行");
        }

        Console.Out.WriteLine();
        Console.Out.WriteLine($"── {StatsText.HumanDate(date)} ──");
        if (load.Error != null) Console.Out.WriteLine($"警告：数据文件解析失败（{load.Error}）");

        Console.Out.WriteLine($"键盘按键：{StatsText.Number(stats.TotalKeyPresses)} 次（{CountPositive(stats.Keyboard)} 种）");
        PrintTop(stats.Keyboard, "  Top 按键：");

        Console.Out.WriteLine($"鼠标点击：{StatsText.Number(stats.TotalMouseClicks)} 次（左 {DailyStats.Get(stats.MouseButtons, "Left")} · 右 {DailyStats.Get(stats.MouseButtons, "Right")} · 中 {DailyStats.Get(stats.MouseButtons, "Middle")} · 侧键1 {DailyStats.Get(stats.MouseButtons, "X1")} · 侧键2 {DailyStats.Get(stats.MouseButtons, "X2")}）");
        Console.Out.WriteLine($"滚轮滚动：{StatsText.Number(stats.TotalWheelNotches)} 格（上 {DailyStats.Get(stats.Wheel, "Up")} · 下 {DailyStats.Get(stats.Wheel, "Down")} · 左 {DailyStats.Get(stats.Wheel, "Left")} · 右 {DailyStats.Get(stats.Wheel, "Right")}）");
        Console.Out.WriteLine($"输入事件合计：{StatsText.Number(stats.TotalInputEvents)}");
        double activePct = stats.ScreenOnSeconds > 0 ? Math.Clamp(stats.ActiveSeconds * 100.0 / stats.ScreenOnSeconds, 0, 100) : 0;
        Console.Out.WriteLine($"屏幕点亮：{StatsText.DurationLong(stats.ScreenOnSeconds)}");
        Console.Out.WriteLine($"活跃时长：{StatsText.DurationLong(stats.ActiveSeconds)}（活跃率 {activePct:F1}%）");
        Console.Out.WriteLine($"空闲时长：{StatsText.DurationLong(stats.IdleSeconds)}");
        Console.Out.WriteLine($"锁屏/离开：{StatsText.DurationLong(stats.LockedSeconds)}" + (stats.ScreenOffSeconds > 0 ? $" · 熄屏 {StatsText.DurationLong(stats.ScreenOffSeconds)}" : ""));
        Console.Out.WriteLine($"常亮累计：{StatsText.DurationLong(stats.KeepAwakeSeconds)}");
        if (stats.FirstInputAt != null) Console.Out.WriteLine($"首次输入：{stats.FirstInputAt}");
        if (stats.LastInputAt != null) Console.Out.WriteLine($"最近输入：{stats.LastInputAt}");
        Console.Out.WriteLine(load.Exists
            ? $"数据文件：{paths.FileForDate(dateText)}（保存于 {load.LastWriteTime:yyyy-MM-dd HH:mm:ss}）"
            : $"数据文件：{paths.FileForDate(dateText)}（尚未生成）");
        return 0;
    }

    private static void PrintTop(Dictionary<string, int> map, string label)
    {
        var sorted = Exporter.SortedDescending(map);
        if (sorted.Count == 0) return;
        var sb = new StringBuilder(label);
        int n = Math.Min(8, sorted.Count);
        for (int i = 0; i < n; i++)
        {
            if (i > 0) sb.Append("  ");
            sb.Append(sorted[i].Key).Append(' ').Append(StatsText.Number(sorted[i].Value));
        }
        Console.Out.WriteLine(sb.ToString());
    }

    private static int CountPositive(Dictionary<string, int> map)
    {
        int n = 0;
        foreach (var pair in map) if (pair.Value > 0) n++;
        return n;
    }

    private static int StopDaemon(AppPaths paths)
    {
        if (!Ipc.IsDaemonRunning(paths, 250))
        {
            Console.Out.WriteLine("后台采集未运行。");
            return 0;
        }
        bool stopped = Ipc.StopDaemon(paths, 3500);
        Console.Out.WriteLine(stopped ? "后台采集已停止，数据已保存。" : "停止失败：后台采集没有在预期时间内退出。");
        return stopped ? 0 : 1;
    }

    private static int InstallAutoStart(AppPaths paths)
    {
        try
        {
            string? dataDirArg = paths.UsesDefaultHome ? null : paths.Home;
            AutoStart.Enable(dataDirArg);
            Console.Out.WriteLine("开机自启：已开启。");
            Console.Out.WriteLine("注册表命令：" + AutoStart.GetCommand());
            bool running = Ipc.TryStartDaemon(paths, wait: true);
            Console.Out.WriteLine(running
                ? "后台采集：已启动。"
                : "后台采集：启动失败，请查看 " + paths.LogFile);
            Console.Out.WriteLine("提示：请把 exe 放在固定位置后再执行本命令；移动 exe 后请重新执行 --install-autostart。");
            return running ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("设置开机自启失败：" + ex.Message);
            return 1;
        }
    }

    private static void PrintAutoStart()
    {
        PrintAutoStartCore();
    }

    private static void PrintAutoStartCore()
    {
        string? cmd = AutoStart.GetCommand();
        if (string.IsNullOrWhiteSpace(cmd))
        {
            Console.Out.WriteLine("开机自启：未开启");
        }
        else
        {
            string marker = AutoStart.MatchesCurrentExe(null) ? "" : "（注册的是其他路径的 exe）";
            Console.Out.WriteLine($"开机自启：已开启{marker}");
            Console.Out.WriteLine("  命令：" + cmd);
        }
    }

    private static int SetKeepAwake(AppPaths paths, string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            Console.Error.WriteLine("用法：KeyMouseStats.exe --keep-awake <off|on|cycle|30m|1h|45s>");
            return 2;
        }

        if (!Ipc.IsDaemonRunning(paths, 250))
        {
            if (!Ipc.TryStartDaemon(paths, wait: true))
            {
                Console.Error.WriteLine("后台采集未运行，且启动失败；请查看 " + paths.LogFile);
                return 1;
            }
        }

        string? response = Ipc.Send("KEEP_AWAKE " + spec, paths, 800);
        if (response == null)
        {
            Console.Error.WriteLine("操作失败：后台采集无响应。");
            return 1;
        }
        if (response.StartsWith("ERR=", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("操作失败：" + response[4..]);
            return 2;
        }

        var status = Ipc.GetStatus(paths, 400);
        if (status != null)
        {
            var ka = status.KeepAwake;
            string text = ka.Mode switch
            {
                KeepAwakeMode.Timed => $"限时，剩余 {StatsText.Clock(ka.RemainingSeconds)}",
                KeepAwakeMode.On => "常开（不自动息屏或睡眠）",
                _ => "关闭",
            };
            Console.Out.WriteLine("屏幕常亮：" + text);
            return 0;
        }
        Console.Out.WriteLine(response);
        return 0;
    }

    private static int ExportData(AppPaths paths, DateOnly date, string format, string? outPath)
    {
        string dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Ipc.IsDaemonRunning(paths, 200))
        {
            Ipc.Send("FLUSH", paths, 500);
            Thread.Sleep(120);
        }

        var load = StatsStore.Load(paths, dateText);
        if (load.Error != null)
        {
            Console.Error.WriteLine("读取数据失败：" + load.Error);
            return 1;
        }
        if (!load.Exists)
        {
            Console.Error.WriteLine($"没有找到 {dateText} 的记录文件：{paths.FileForDate(dateText)}");
            return 1;
        }

        string exported = format switch
        {
            "csv" => Exporter.ExportCsv(paths, load.Stats, outPath),
            "json" => Exporter.ExportJson(paths, load.Stats, outPath),
            _ => throw new ArgumentException("--format 仅支持 csv 或 json。"),
        };
        Console.Out.WriteLine("已导出：" + exported);
        return 0;
    }

    private static int PrintWhere(AppPaths paths)
    {
        Console.Out.WriteLine("程序路径：" + (Environment.ProcessPath ?? "(未知)"));
        Console.Out.WriteLine("数据目录：" + paths.Home);
        Console.Out.WriteLine("每日数据：" + paths.DataDir);
        Console.Out.WriteLine("导出目录：" + paths.ExportDir);
        Console.Out.WriteLine("日志文件：" + paths.LogFile);
        PrintAutoStartCore();
        return 0;
    }

    private static void PrintHelp()
    {
        Console.Out.WriteLine($"""
KeyMouseStats {Version} — 每日键盘、鼠标与屏幕使用时长统计

用法：
  KeyMouseStats.exe                 启动交互式 TUI（自动拉起后台采集）
  KeyMouseStats.exe --once          输出一帧纯文本快照后退出（不启动后台）
  KeyMouseStats.exe --daemon        无窗口后台采集
  KeyMouseStats.exe --status        查看后台状态与今日统计
  KeyMouseStats.exe --stop          停止后台采集并保存数据
  KeyMouseStats.exe --export [csv|json] [--date yyyy-MM-dd] [--out 文件]
                                    导出某天统计（默认今天、CSV）
  KeyMouseStats.exe --keep-awake <off|on|cycle|30m|1h|45s>
                                    控制屏幕常亮（限时 / 常开）
  KeyMouseStats.exe --install-autostart   注册当前用户登录自启并启动后台采集
  KeyMouseStats.exe --uninstall-autostart 取消登录自启
  KeyMouseStats.exe --autostart-status    查看自启注册状态
  KeyMouseStats.exe --where         查看程序、数据和日志位置
  KeyMouseStats.exe --version       显示版本
  KeyMouseStats.exe --help          显示本帮助

TUI 快捷键：
  Q / Esc 退出          ←/→ 切换日期（前一天 / 后一天）    T 回到今天
  Tab / V 切换视图      总览 ⇄ 全部按键明细               ↑/↓ 翻页（明细视图）
  K 切换屏幕常亮        关 → 30 分钟 → 1 小时 → 2 小时 → 常开 → 关
  A 开关开机自启        E 导出当前日期 CSV                R 刷新 / 重新拉起后台
  空格键、鼠标按键和滚轮都会被统计；移动鼠标本身不计数。

常用选项：
  --data-dir <目录>     自定义数据目录（默认 %LOCALAPPDATA%\KeyMouseStats）
  --date yyyy-MM-dd     TUI 初始日期 / 导出日期
  --once --width 100 --height 30   非交互快照尺寸（最小 80×26）
  --view overview|keyboard         指定初始视图（可配合 --once 输出键盘明细快照）
  --page N             指定初始页码（1 起）

说明：
  · 数据按本地自然日保存为 JSON，每 2 秒原子写入一次。
  · 默认忽略 SendInput 等注入事件；设置环境变量 KEYMOUSE_STATS_COUNT_INJECTED=1 可计入（用于测试）。
  · 开机自启写入 HKCU\Software\Microsoft\Windows\CurrentVersion\Run，无需管理员权限。
""");
    }
}