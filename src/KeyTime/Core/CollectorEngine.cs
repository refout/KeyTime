using System.Globalization;

namespace KeyTime.Core;

/// <summary>
/// Platform-independent collection state: counters, wheel accumulation, day rollover,
/// second-by-second duration accounting and atomic persistence.
/// All public methods are thread-safe so native callbacks and the control loop can share it.
/// </summary>
public sealed class CollectorEngine
{
    private const double IdleThresholdSeconds = 60.0;
    private const double FlushIntervalSeconds = 2.0;

    private readonly object _gate = new();
    private readonly AppPaths _paths;

    private DailyStats _stats;
    private DateTime _lastTick;
    private DateTime _lastFlush;
    private DateTime _lastInput = DateTime.MinValue;
    private double _secondAccumulator;
    private bool _dirty;

    private int _wheelVerticalRemainder;
    private int _wheelHorizontalRemainder;

    public bool CountInjected { get; }
    public bool TestApi { get; }
    public bool TestForceUnlocked { get; }
    public bool TestIsolateInput { get; }

    public AppPaths Paths => _paths;

    public CollectorEngine(AppPaths paths)
    {
        _paths = paths;
        CountInjected = Environment.GetEnvironmentVariable("KEYTIME_COUNT_INJECTED") == "1";
        TestApi = Environment.GetEnvironmentVariable("KEYTIME_TEST_API") == "1";
        TestForceUnlocked = TestApi && Environment.GetEnvironmentVariable("KEYTIME_TEST_UNLOCKED") == "1";
        TestIsolateInput = TestApi && Environment.GetEnvironmentVariable("KEYTIME_TEST_ISOLATE") == "1";

        string today = AppPaths.TodayString();
        var load = StatsStore.Load(_paths, today);
        _stats = load.Stats;
        _dirty = false;
        _lastTick = DateTime.Now;
        _lastFlush = _lastTick;
        if (load.Error != null)
        {
            DaemonLog.Write(_paths, "warning: existing stats file could not be parsed, starting fresh: " + load.Error);
        }
    }

    public string Today
    {
        get { lock (_gate) return _stats.Date; }
    }

    // ------------------------------------------------------------------ input events

    public void OnKey(string key, DateTime now)
    {
        if (string.IsNullOrEmpty(key)) return;
        lock (_gate)
        {
            EnsureCurrentDay(now);
            _stats.Keyboard.TryGetValue(key, out int current);
            _stats.Keyboard[key] = current + 1;
            RegisterInput(now);
        }
    }

    public void OnMouseButton(string button, DateTime now)
    {
        if (string.IsNullOrEmpty(button)) return;
        lock (_gate)
        {
            EnsureCurrentDay(now);
            _stats.MouseButtons.TryGetValue(button, out int current);
            _stats.MouseButtons[button] = current + 1;
            RegisterInput(now);
        }
    }

    /// <summary>Accumulates raw wheel deltas so high-resolution wheels count one notch per 120 units.</summary>
    public void OnWheel(bool horizontal, int delta, DateTime now)
    {
        if (delta == 0) return;
        lock (_gate)
        {
            EnsureCurrentDay(now);
            ref int remainder = ref (horizontal ? ref _wheelHorizontalRemainder : ref _wheelVerticalRemainder);
            string positiveName = horizontal ? "Right" : "Up";
            string negativeName = horizontal ? "Left" : "Down";

            if ((remainder > 0 && delta < 0) || (remainder < 0 && delta > 0)) remainder = 0;
            remainder += delta;

            bool counted = false;
            while (Math.Abs(remainder) >= 120)
            {
                if (remainder > 0)
                {
                    remainder -= 120;
                    _stats.Wheel.TryGetValue(positiveName, out int v);
                    _stats.Wheel[positiveName] = v + 1;
                }
                else
                {
                    remainder += 120;
                    _stats.Wheel.TryGetValue(negativeName, out int v);
                    _stats.Wheel[negativeName] = v + 1;
                }
                counted = true;
            }

            if (counted) RegisterInput(now);
        }
    }

    public void ApplyInput(RawInputEvent ev)
    {
        var now = DateTime.Now;
        switch (ev.Kind)
        {
            case InputEventKind.Key:
                OnKey(ev.Name, now);
                break;
            case InputEventKind.MouseButton:
                OnMouseButton(ev.Name, now);
                break;
            case InputEventKind.WheelVertical:
                OnWheel(horizontal: false, ev.Delta, now);
                break;
            case InputEventKind.WheelHorizontal:
                OnWheel(horizontal: true, ev.Delta, now);
                break;
        }
    }

    private void RegisterInput(DateTime now)
    {
        if (_stats.FirstInputAt == null)
        {
            _stats.FirstInputAt = StatsText.Timestamp(now);
        }
        _stats.LastInputAt = StatsText.Timestamp(now);
        _lastInput = now;
        _dirty = true;
    }

    // ------------------------------------------------------------------ timers / persistence

    /// <summary>Drives 1-second accounting. Call roughly every 200-400 ms on the daemon thread.</summary>
    public void Advance(DateTime now, bool paused, bool displayOn)
    {
        lock (_gate)
        {
            EnsureCurrentDay(now);

            double dt = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (dt > 0 && dt < 5.0)
            {
                _secondAccumulator += dt;
            }

            while (_secondAccumulator >= 1.0)
            {
                _secondAccumulator -= 1.0;
                OnSecond(now, paused, displayOn);
            }
        }
    }

    private void OnSecond(DateTime now, bool paused, bool displayOn)
    {
        _stats.RuntimeSeconds++;

        if (paused)
        {
            _stats.LockedSeconds++;
        }
        else if (displayOn)
        {
            _stats.ScreenOnSeconds++;
            if (_lastInput != DateTime.MinValue && (now - _lastInput).TotalSeconds <= IdleThresholdSeconds)
                _stats.ActiveSeconds++;
            else
                _stats.IdleSeconds++;
        }
        else
        {
            _stats.ScreenOffSeconds++;
        }

        _dirty = true;
    }

    public bool NeedsFlush(DateTime now, bool force = false)
    {
        lock (_gate)
        {
            if (force) return true;
            return _dirty && (now - _lastFlush).TotalSeconds >= FlushIntervalSeconds;
        }
    }

    public void Flush(DateTime now)
    {
        lock (_gate)
        {
            _stats.UpdatedAt = StatsText.Timestamp(now);
            StatsStore.SaveAtomic(_paths, _stats);
            _dirty = false;
            _lastFlush = now;
        }
    }

    public void FlushIfNeeded()
    {
        lock (_gate)
        {
            if (_dirty || !File.Exists(_paths.FileForDate(_stats.Date)))
            {
                Flush(DateTime.Now);
            }
        }
    }

    public string ExportTodayCsv()
    {
        lock (_gate)
        {
            return Exporter.ExportCsv(_paths, _stats);
        }
    }

    private void EnsureCurrentDay(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (string.Equals(today, _stats.Date, StringComparison.Ordinal)) return;

        if (_dirty)
        {
            try { Flush(now); }
            catch (Exception ex) { DaemonLog.Write(_paths, "rollover flush failed: " + ex.Message); }
        }

        _stats = new DailyStats { Date = today };
        _wheelVerticalRemainder = 0;
        _wheelHorizontalRemainder = 0;
        _dirty = true;
        _lastFlush = DateTime.MinValue;
        DaemonLog.Write(_paths, "new day: " + today);
    }

    // ------------------------------------------------------------------ summary / test hooks

    public string BuildTrayTip()
    {
        lock (_gate)
        {
            var s = _stats;
            return $"KeyTime · 今日 键盘 {StatsText.Number(s.TotalKeyPresses)} · 鼠标 {StatsText.Number(s.TotalMouseClicks)} · 滚轮 {StatsText.Number(s.TotalWheelNotches)} · 亮屏 {StatsText.Duration(s.ScreenOnSeconds)}";
        }
    }

    public string BuildTraySummary()
    {
        lock (_gate)
        {
            var s = _stats;
            return $"今日 键盘 {StatsText.Number(s.TotalKeyPresses)} · 鼠标 {StatsText.Number(s.TotalMouseClicks)} · 滚轮 {StatsText.Number(s.TotalWheelNotches)}";
        }
    }

    public string BuildStatus()
    {
        lock (_gate)
        {
            return $"RUNNING=1\nPID={Environment.ProcessId}\nTODAY={_stats.Date}";
        }
    }

    public void SimulateKey(string key, int count)
    {
        var now = DateTime.Now;
        lock (_gate)
        {
            EnsureCurrentDay(now);
            for (int i = 0; i < count; i++)
            {
                _stats.Keyboard.TryGetValue(key, out int current);
                _stats.Keyboard[key] = current + 1;
            }
            RegisterInput(now);
        }
    }

    public void SimulateMouseButton(string button, int count)
    {
        var now = DateTime.Now;
        lock (_gate)
        {
            EnsureCurrentDay(now);
            for (int i = 0; i < count; i++)
            {
                _stats.MouseButtons.TryGetValue(button, out int current);
                _stats.MouseButtons[button] = current + 1;
            }
            RegisterInput(now);
        }
    }

    public void SimulateWheel(bool horizontal, int delta, int count)
    {
        var now = DateTime.Now;
        lock (_gate)
        {
            for (int i = 0; i < count; i++)
            {
                // Reentrant lock: call the same accumulation path used by real input.
                OnWheel(horizontal, delta, now);
            }
        }
    }
}