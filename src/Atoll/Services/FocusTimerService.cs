using System.Diagnostics;
using System.Windows.Threading;
using Atoll.Models;

namespace Atoll.Services;

public sealed class FocusTimerService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly AmbientNoiseService _noise;
    private readonly DispatcherTimer _tickTimer;
    private readonly Stopwatch _stopwatch = new();

    private TimeSpan _targetDuration = TimeSpan.FromMinutes(25);
    private TimeSpan _accumulatedElapsed = TimeSpan.Zero;
    private TimeSpan _lastLapTotal = TimeSpan.Zero;
    private readonly List<StopwatchLap> _laps = [];

    public FocusMode Mode { get; private set; } = FocusMode.Zen;
    public AmbientNoiseType SelectedNoise { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsBreakPhase { get; private set; }
    public bool IsZenDimActive => IsRunning && Mode == FocusMode.Zen && _settings.Current.ZenDimScreen;

    public TimeSpan ConfiguredDuration => _targetDuration;
    public IReadOnlyList<StopwatchLap> Laps => _laps;

    public TimeSpan Elapsed => _accumulatedElapsed + (IsRunning ? _stopwatch.Elapsed : TimeSpan.Zero);

    public TimeSpan Remaining
    {
        get
        {
            var rem = _targetDuration - Elapsed;
            return rem > TimeSpan.Zero ? rem : TimeSpan.Zero;
        }
    }

    public double Progress
    {
        get
        {
            if (Mode == FocusMode.Stopwatch || _targetDuration <= TimeSpan.Zero) return 0;
            return Math.Clamp(Elapsed.TotalSeconds / _targetDuration.TotalSeconds, 0, 1);
        }
    }

    public event EventHandler? Tick;
    public event EventHandler? StateChanged;
    public event EventHandler<string>? SessionCompleted;

    public FocusTimerService(SettingsService settings, AmbientNoiseService noise)
    {
        _settings = settings;
        _noise = noise;
        SelectedNoise = settings.Current.ZenDefaultNoise;
        _targetDuration = TimeSpan.FromMinutes(Math.Clamp(settings.Current.ZenMinutes, 1, 1440));

        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _tickTimer.Tick += OnTimerTick;
        _settings.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (IsRunning && (Mode == FocusMode.Zen || Mode == FocusMode.Pomodoro) && SelectedNoise != AmbientNoiseType.Off)
        {
            _noise.SetNoise(SelectedNoise, settings.AmbientNoiseVolume);
        }
    }

    public void SelectMode(FocusMode mode)
    {
        if (Mode == mode) return;
        StopAndReset(notify: false);
        Mode = mode;

        _targetDuration = mode switch
        {
            FocusMode.Pomodoro => TimeSpan.FromMinutes(Math.Clamp(_settings.Current.PomodoroMinutes, 1, 1440)),
            FocusMode.Zen => TimeSpan.FromMinutes(Math.Clamp(_settings.Current.ZenMinutes, 1, 1440)),
            FocusMode.Timer => TimeSpan.FromSeconds(Math.Clamp(_settings.Current.CustomTimerSeconds, 5, 86400)),
            FocusMode.Stopwatch => TimeSpan.Zero,
            _ => TimeSpan.FromMinutes(25)
        };

        _tickTimer.Interval = mode == FocusMode.Stopwatch
            ? TimeSpan.FromMilliseconds(33)
            : TimeSpan.FromMilliseconds(250);

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetNoise(AmbientNoiseType noise)
    {
        SelectedNoise = noise;
        if (IsRunning && (Mode == FocusMode.Zen || Mode == FocusMode.Pomodoro))
        {
            _noise.SetNoise(noise, _settings.Current.AmbientNoiseVolume);
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AdjustDuration(TimeSpan delta)
    {
        if (IsRunning || Mode == FocusMode.Stopwatch) return;
        var min = Mode == FocusMode.Timer ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1);
        var max = IsBreakPhase ? TimeSpan.FromHours(1) : TimeSpan.FromHours(24);
        var next = _targetDuration + delta;
        if (next < min) next = min;
        if (next > max) next = max;
        _targetDuration = next;

        switch (Mode)
        {
            case FocusMode.Pomodoro when IsBreakPhase: _settings.Current.ShortBreakMinutes = (int)Math.Round(next.TotalMinutes); break;
            case FocusMode.Pomodoro: _settings.Current.PomodoroMinutes = (int)Math.Round(next.TotalMinutes); break;
            case FocusMode.Zen: _settings.Current.ZenMinutes = (int)Math.Round(next.TotalMinutes); break;
            case FocusMode.Timer: _settings.Current.CustomTimerSeconds = (int)Math.Round(next.TotalSeconds); break;
        }
        _settings.Save();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleStartPause()
    {
        if (IsRunning) Pause();
        else Start();
    }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        _stopwatch.Restart();
        _tickTimer.Interval = Mode == FocusMode.Stopwatch
            ? TimeSpan.FromMilliseconds(33)
            : TimeSpan.FromMilliseconds(250);
        _tickTimer.Start();

        if ((Mode == FocusMode.Zen || Mode == FocusMode.Pomodoro) && SelectedNoise != AmbientNoiseType.Off)
        {
            _noise.SetNoise(SelectedNoise, _settings.Current.AmbientNoiseVolume);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        if (!IsRunning) return;
        _accumulatedElapsed += _stopwatch.Elapsed;
        _stopwatch.Reset();
        IsRunning = false;
        _tickTimer.Stop();
        _noise.Stop();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StopAndReset(bool notify = true)
    {
        _stopwatch.Reset();
        _accumulatedElapsed = TimeSpan.Zero;
        _lastLapTotal = TimeSpan.Zero;
        _laps.Clear();
        IsRunning = false;
        if (IsBreakPhase)
            _targetDuration = TimeSpan.FromMinutes(Math.Clamp(_settings.Current.PomodoroMinutes, 1, 1440));
        IsBreakPhase = false;
        _tickTimer.Stop();
        _noise.Stop();
        if (notify) StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RecordLap()
    {
        if (Mode != FocusMode.Stopwatch || !IsRunning) return;
        var total = Elapsed;
        var split = total - _lastLapTotal;
        _lastLapTotal = total;
        _laps.Insert(0, new StopwatchLap
        {
            Index = _laps.Count + 1,
            Split = split,
            Total = total
        });
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public string FormatClosedPillText()
    {
        if (Mode == FocusMode.Stopwatch)
        {
            var e = Elapsed;
            return e.TotalHours >= 1
                ? $"{(int)e.TotalHours}:{e.Minutes:D2}:{e.Seconds:D2}"
                : $"{e.Minutes:D2}:{e.Seconds:D2}";
        }
        return FormatCountdown(Remaining);
    }

    internal static string FormatCountdown(TimeSpan remaining)
    {
        var rem = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
        return rem.TotalHours >= 1
            ? $"{(int)rem.TotalHours}:{rem.Minutes:D2}:{rem.Seconds:D2}"
            : $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}";
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!IsRunning) return;

        if (Mode != FocusMode.Stopwatch && Remaining <= TimeSpan.Zero)
        {
            _stopwatch.Reset();
            _accumulatedElapsed = TimeSpan.Zero;
            IsRunning = false;
            _tickTimer.Stop();
            _noise.Stop();

            if (Mode == FocusMode.Pomodoro)
            {
                if (!IsBreakPhase)
                {
                    IsBreakPhase = true;
                    _targetDuration = TimeSpan.FromMinutes(Math.Clamp(_settings.Current.ShortBreakMinutes, 1, 60));
                    SessionCompleted?.Invoke(this, "Focus session complete. Time for a break");
                }
                else
                {
                    IsBreakPhase = false;
                    _targetDuration = TimeSpan.FromMinutes(Math.Clamp(_settings.Current.PomodoroMinutes, 1, 1440));
                    SessionCompleted?.Invoke(this, "Break complete. Ready to focus");
                }
            }
            else
            {
                var label = Mode == FocusMode.Zen ? "Zen session complete" : "Timer finished";
                SessionCompleted?.Invoke(this, label);
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        Tick?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _settings.SettingsChanged -= OnSettingsChanged;
        _tickTimer.Stop();
        _noise.Stop();
    }
}
