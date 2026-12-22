using System.Diagnostics;
using System.Globalization;
using System.Text;
using KeyTime.Core;
using KeyTime.Platform;

namespace KeyTime.Tui;

public static class TuiApp
{
    public static int Run(AppPaths paths, DateOnly? initialDate, bool once, bool noColor, int? widthOverride, int? heightOverride, int initialView = 0, int initialPage = 0)
    {
        bool interactive = !once && !noColor && !Console.IsInputRedirected && !Console.IsOutputRedirected;

        var app = new Session(paths, initialDate, interactive, initialView, initialPage);
        if (interactive)
        {
            app.RunInteractive();
        }
        else
        {
            app.RunSnapshot(widthOverride ?? 100, heightOverride ?? 30);
        }
        return 0;
    }

    private sealed class Session
    {
        private readonly AppPaths _paths;
        private readonly bool _interactive;
        private readonly TuiModel _model;
        private readonly StringBuilder _frame = new(8192);

        private bool _quit;
        private string? _toast;
        private bool _toastError;
        private DateTime _toastUntil;
        private bool _needsRender = true;
        private DateTime _lastRefresh = DateTime.MinValue;
        private DateTime _lastRender = DateTime.MinValue;
        private int _lastPerPage = 1;
        private int _lastPages = 1;
        private int _lastWidth;
        private int _lastHeight;

        public Session(AppPaths paths, DateOnly? initialDate, bool interactive, int initialView, int initialPage)
        {
            _paths = paths;
            _interactive = interactive;
            var now = DateTime.Now;
            var today = DateOnly.FromDateTime(now);
            _model = new TuiModel
            {
                Today = today,
                SelectedDate = initialDate ?? today,
                FollowToday = initialDate == null,
                Now = now,
                Interactive = interactive,
                View = Math.Clamp(initialView, 0, 1),
                KeyPage = Math.Max(0, initialPage),
            };
        }

        public void RunSnapshot(int width, int height)
        {
            Refresh(tryStart: false);
            _model.Interactive = false;
            _model.Toast = null;
            width = Math.Clamp(width, 20, 240);
            height = Math.Clamp(height, 10, 80);

            var screen = new Screen(width, height);
            Dashboard.Render(screen, _model);
            string[] lines = screen.ToPlainLines();
            var sb = new StringBuilder(width * height + 64);
            foreach (string line in lines)
            {
                sb.Append(line).Append('\n');
            }
            Console.Out.Write(sb.ToString());
            Console.Out.Flush();
        }

        public void RunInteractive()
        {
            ConsoleBridge.EnableVirtualTerminal();
            try { Console.TreatControlCAsInput = false; } catch { }
            try { Console.Title = "KeyTime"; } catch { }

            ConsoleCancelEventHandler cancelHandler = (_, e) =>
            {
                e.Cancel = true;
                _quit = true;
            };
            Console.CancelKeyPress += cancelHandler;

            bool started = Ipc.TryStartDaemon(_paths, wait: true);
            Refresh(tryStart: false);
            if (!started && _model.Daemon == null)
            {
                ShowToast("后台采集启动失败，请按 R 重试或查看 daemon.log", error: true, durationMs: 5000);
            }

            Console.Out.Write("\x1b[?1049h\x1b[?25l\x1b[2J\x1b[H");
            Console.Out.Flush();

            try
            {
                while (!_quit)
                {
                    HandleInput();

                    long nowTick = Environment.TickCount64;
                    if (nowTick - _lastRefreshTick >= 500)
                    {
                        Refresh(tryStart: false);
                    }

                    if (_needsRender || nowTick - _lastRenderTick >= 200)
                    {
                        RenderInteractive();
                    }

                    Thread.Sleep(25);
                }
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
                try
                {
                    Console.Out.Write("\x1b[0m\x1b[?25h\x1b[?1049l");
                    Console.Out.Flush();
                }
                catch
                {
                    // Terminal may already be gone.
                }
            }
        }

        private long _lastRefreshTick;
        private long _lastRenderTick;

        private void RenderInteractive()
        {
            var (w, h) = ConsoleBridge.GetSize(100, 30);
            if (w != _lastWidth || h != _lastHeight)
            {
                _lastWidth = w;
                _lastHeight = h;
                _needsRender = true;
            }

            var screen = new Screen(w, h);
            var info = Dashboard.Render(screen, _model);
            _model.KeyPage = info.KeyPage;
            _lastPerPage = Math.Max(1, info.KeysPerPage);
            _lastPages = Math.Max(1, info.TotalKeyPages);

            Console.Out.Write(screen.ToAnsiFrame(_frame));
            Console.Out.Flush();

            _lastRenderTick = Environment.TickCount64;
            _needsRender = false;
        }

        // ------------------------------------------------------------------ data

        private void Refresh(bool tryStart)
        {
            var now = DateTime.Now;
            _model.Now = now;
            _model.Today = DateOnly.FromDateTime(now);
            if (_model.FollowToday) _model.SelectedDate = _model.Today;

            if (tryStart && _model.Daemon == null)
            {
                Ipc.TryStartDaemon(_paths, wait: true);
            }

            var status = Ipc.GetStatus(_paths, 350);
            _model.Daemon = status;

            string date = _model.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var load = StatsStore.Load(_paths, date);
            _model.Stats = load.Stats;
            _model.StatsExists = load.Exists;
            _model.StatsMtime = load.LastWriteTime;
            _model.StatsError = load.Error;

            _model.AutoStartEnabled = AutoStart.IsEnabled();
            string? dataDirArg = _paths.UsesDefaultHome ? null : _paths.Home;
            _model.AutoStartMatches = AutoStart.MatchesCurrentExe(dataDirArg);

            if (_toast != null && now >= _toastUntil)
            {
                _toast = null;
            }
            _model.Toast = _toast;
            _model.ToastError = _toastError;

            _lastRefreshTick = Environment.TickCount64;
            _needsRender = true;
        }

        private void ShowToast(string message, bool error = false, int durationMs = 3200)
        {
            _toast = message;
            _toastError = error;
            _toastUntil = DateTime.Now.AddMilliseconds(durationMs);
            _model.Toast = _toast;
            _model.ToastError = _toastError;
            _needsRender = true;
        }

        // ------------------------------------------------------------------ input

        private void HandleInput()
        {
            try
            {
                while (!_quit && Console.KeyAvailable)
                {
                    var key = Console.ReadKey(intercept: true);
                    HandleKey(key);
                }
            }
            catch
            {
                // Input became unavailable (terminal closed / redirected); leave the TUI cleanly.
                _quit = true;
            }
        }

        private void HandleKey(ConsoleKeyInfo key)
        {
            switch (key.Key)
            {
                case ConsoleKey.Q:
                case ConsoleKey.Escape:
                    _quit = true;
                    break;
                case ConsoleKey.LeftArrow:
                    ChangeDate(-1);
                    break;
                case ConsoleKey.RightArrow:
                    ChangeDate(1);
                    break;
                case ConsoleKey.Tab:
                    _model.View = _model.View == 0 ? 1 : 0;
                    _model.KeyPage = 0;
                    _needsRender = true;
                    break;
                case ConsoleKey.UpArrow:
                case ConsoleKey.PageUp:
                    if (_model.View == 1) PageKeys(-1);
                    break;
                case ConsoleKey.DownArrow:
                case ConsoleKey.PageDown:
                    if (_model.View == 1) PageKeys(1);
                    break;
                case ConsoleKey.A:
                    ToggleAutoStart();
                    break;
                case ConsoleKey.E:
                    ExportCurrent();
                    break;
                case ConsoleKey.R:
                case ConsoleKey.F5:
                    RefreshKey();
                    break;
                case ConsoleKey.O:
                    OpenDataDirectory();
                    break;
                case ConsoleKey.T:
                    GoToday();
                    break;
                default:
                    if (key.KeyChar == '[') ChangeDate(-1);
                    else if (key.KeyChar == ']') ChangeDate(1);
                    else if (key.KeyChar == 'v' || key.KeyChar == 'V')
                    {
                        _model.View = _model.View == 0 ? 1 : 0;
                        _model.KeyPage = 0;
                        _needsRender = true;
                    }
                    break;
            }
        }

        private void ChangeDate(int delta)
        {
            var next = _model.SelectedDate.AddDays(delta);
            if (next > _model.Today)
            {
                return; // 已是今天，不再弹出提示行
            }
            _model.SelectedDate = next;
            _model.FollowToday = next == _model.Today;
            _model.KeyPage = 0;
            Refresh(tryStart: false);
        }

        private void GoToday()
        {
            if (_model.SelectedDate == _model.Today && _model.FollowToday)
            {
                _needsRender = true;
                return;
            }
            _model.FollowToday = true;
            _model.SelectedDate = _model.Today;
            _model.KeyPage = 0;
            Refresh(tryStart: false);
        }

        private void PageKeys(int delta)
        {
            if (_lastPages <= 1)
            {
                return;
            }
            int next = Math.Clamp(_model.KeyPage + delta, 0, _lastPages - 1);
            if (next != _model.KeyPage)
            {
                _model.KeyPage = next;
                _needsRender = true;
            }
        }

        private void ToggleAutoStart()
        {
            bool wasEnabled = AutoStart.IsEnabled();
            if (wasEnabled)
            {
                AutoStart.Disable();
                Refresh(tryStart: false);
                ShowToast("开机自启已关闭（当前后台采集继续运行）");
                return;
            }

            try
            {
                string? dataDirArg = _paths.UsesDefaultHome ? null : _paths.Home;
                AutoStart.Enable(dataDirArg);
                Refresh(tryStart: false);
                ShowToast("开机自启已开启，下次登录将自动后台采集");
            }
            catch (Exception ex)
            {
                Refresh(tryStart: false);
                ShowToast("设置开机自启失败：" + ex.Message, error: true, durationMs: 5000);
            }
        }

        private void ExportCurrent()
        {
            try
            {
                Ipc.Send("FLUSH", _paths, 500);
                Thread.Sleep(100);
                string date = _model.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var load = StatsStore.Load(_paths, date);
                string path = Exporter.ExportCsv(_paths, load.Stats);
                ShowToast("已导出 CSV：" + path, durationMs: 5000);
            }
            catch (Exception ex)
            {
                ShowToast("导出失败：" + ex.Message, error: true, durationMs: 5000);
            }
        }

        private void OpenDataDirectory()
        {
            try
            {
                Directory.CreateDirectory(_paths.DataDir);
                string date = _model.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string file = _paths.FileForDate(date);

                if (OperatingSystem.IsWindows())
                {
                    string args = File.Exists(file)
                        ? "/select,\"" + file + "\""
                        : "\"" + _paths.DataDir + "\"";
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = args,
                        UseShellExecute = true,
                    });
                    return;
                }

                var psi = new ProcessStartInfo { UseShellExecute = false };
                if (OperatingSystem.IsMacOS())
                {
                    psi.FileName = "open";
                    if (File.Exists(file))
                    {
                        psi.ArgumentList.Add("-R");
                        psi.ArgumentList.Add(file);
                    }
                    else
                    {
                        psi.ArgumentList.Add(_paths.DataDir);
                    }
                }
                else
                {
                    psi.FileName = "xdg-open";
                    psi.ArgumentList.Add(_paths.DataDir);
                }
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowToast("打开目录失败：" + ex.Message, error: true, durationMs: 5000);
            }
        }

        private void RefreshKey()
        {
            bool hadDaemon = _model.Daemon != null;
            if (!hadDaemon)
            {
                Ipc.TryStartDaemon(_paths, wait: true);
            }
            Refresh(tryStart: false);
            if (_model.Daemon != null)
            {
                ShowToast(hadDaemon ? "已刷新" : "已启动后台采集");
            }
            else
            {
                ShowToast("后台采集未运行，启动失败；请查看 daemon.log", error: true, durationMs: 5000);
            }
        }
    }
}