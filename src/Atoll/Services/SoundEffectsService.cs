using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Atoll.Services;

public sealed class SoundEffectsService : IDisposable
{
    private const int SampleRate = 44100;
    private readonly SettingsService _settings;
    private readonly float[] _zenBellBuffer;
    private readonly float[] _alertPingBuffer;
    private readonly float[] _tactileTickBuffer;
    private readonly object _audioLock = new();

    private WaveOutEvent? _output;
    private MixingSampleProvider? _mixer;
    private System.Threading.Timer? _idleSleepTimer;
    private DateTimeOffset _lastTickUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public SoundEffectsService(SettingsService settings)
    {
        _settings = settings;
        _zenBellBuffer = SynthesizeZenBell();
        _alertPingBuffer = SynthesizeAlertPing();
        _tactileTickBuffer = SynthesizeTactileTick();
    }

    public void PlayZenBell(bool forcePreview = false)
    {
        if (!forcePreview && (!_settings.Current.EnableTimerChime || NotificationService.IsWindowsDoNotDisturbActive()))
            return;
        EnqueueSound(_zenBellBuffer);
    }

    public void PlayAlertPing(bool forcePreview = false)
    {
        if (!forcePreview && (!_settings.Current.EnableAlertChime || NotificationService.IsWindowsDoNotDisturbActive()))
            return;
        EnqueueSound(_alertPingBuffer);
    }

    public void PlayTactileTick(bool forcePreview = false)
    {
        if (!forcePreview && !_settings.Current.EnableTactileUiTicks) return;
        var now = DateTimeOffset.UtcNow;
        if (!forcePreview && (now - _lastTickUtc).TotalMilliseconds < 45) return;
        _lastTickUtc = now;
        EnqueueSound(_tactileTickBuffer);
    }

    private void EnqueueSound(float[] samples)
    {
        lock (_audioLock)
        {
            if (_disposed) return;
            try
            {
                if (_output is null || _mixer is null)
                {
                    _mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1))
                    {
                        ReadFully = true
                    };
                    _output = new WaveOutEvent { DesiredLatency = 65 };
                    _output.Init(_mixer);
                    _output.Play();
                }
                else if (_output.PlaybackState != PlaybackState.Playing)
                {
                    _output.Play();
                }

                _mixer.AddMixerInput(new MemorySampleProvider(samples));
                ResetIdleSleepTimerLocked();
            }
            catch
            {
                TearDownAudioLocked();
            }
        }
    }

    private void ResetIdleSleepTimerLocked()
    {
        _idleSleepTimer?.Dispose();
        _idleSleepTimer = new System.Threading.Timer(_ =>
        {
            lock (_audioLock)
            {
                if (_output is not null && _mixer is not null && !_mixer.MixerInputs.Any())
                    TearDownAudioLocked();
            }
        }, null, 4200, Timeout.Infinite);
    }

    private void TearDownAudioLocked()
    {
        if (_output is not null)
        {
            try { _output.Stop(); } catch { }
            try { _output.Dispose(); } catch { }
            _output = null;
        }
        _mixer = null;
    }

    private static float[] SynthesizeZenBell()
    {
        int len = (int)(SampleRate * 1.55);
        var buf = new float[len];
        double f1 = 523.25, f2 = 783.99, f3 = 1046.50, f4 = 1567.98;

        for (int i = 0; i < len; i++)
        {
            double t = i / (double)SampleRate;
            double attack = Math.Min(1.0, t / 0.018);
            double sample =
                Math.Sin(2 * Math.PI * f1 * t) * 0.42 * Math.Exp(-t * 2.4) +
                Math.Sin(2 * Math.PI * f2 * t) * 0.28 * Math.Exp(-t * 3.2) +
                Math.Sin(2 * Math.PI * f3 * t) * 0.16 * Math.Exp(-t * 4.5) +
                Math.Sin(2 * Math.PI * f4 * t) * 0.07 * Math.Exp(-t * 6.0);
            buf[i] = (float)(sample * attack * 0.24);
        }
        return buf;
    }

    private static float[] SynthesizeAlertPing()
    {
        int len = (int)(SampleRate * 0.34);
        var buf = new float[len];
        for (int i = 0; i < len; i++)
        {
            double t = i / (double)SampleRate;
            double note1 = t < 0.18
                ? Math.Sin(2 * Math.PI * 659.25 * t) * Math.Min(1.0, t / 0.008) * Math.Exp(-t * 18.0)
                : 0;
            double t2 = t - 0.085;
            double note2 = t2 > 0
                ? Math.Sin(2 * Math.PI * 880.0 * t2) * Math.Min(1.0, t2 / 0.008) * Math.Exp(-t2 * 14.0)
                : 0;
            buf[i] = (float)((note1 * 0.55 + note2 * 0.72) * 0.18);
        }
        return buf;
    }

    private static float[] SynthesizeTactileTick()
    {
        int len = (int)(SampleRate * 0.015);
        var buf = new float[len];
        double phase = 0;
        for (int i = 0; i < len; i++)
        {
            double t = i / (double)SampleRate;
            double freq = 1150.0 * Math.Exp(-t * 90.0) + 380.0;
            phase += 2 * Math.PI * freq / SampleRate;
            double env = Math.Min(1.0, t / 0.0012) * Math.Exp(-t * 240.0);
            buf[i] = (float)(Math.Sin(phase) * env * 0.065);
        }
        return buf;
    }

    public void Dispose()
    {
        lock (_audioLock)
        {
            _disposed = true;
            _idleSleepTimer?.Dispose();
            _idleSleepTimer = null;
            TearDownAudioLocked();
        }
    }

    private sealed class MemorySampleProvider : ISampleProvider
    {
        private readonly float[] _data;
        private int _pos;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);

        public MemorySampleProvider(float[] data) => _data = data;

        public int Read(float[] buffer, int offset, int count)
        {
            int remaining = _data.Length - _pos;
            int toCopy = Math.Min(remaining, count);
            if (toCopy > 0)
            {
                Array.Copy(_data, _pos, buffer, offset, toCopy);
                _pos += toCopy;
            }
            return toCopy;
        }
    }
}
