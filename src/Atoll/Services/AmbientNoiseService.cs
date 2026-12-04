using NAudio.Wave;
using Atoll.Models;

namespace Atoll.Services;

public sealed class AmbientNoiseService : IDisposable
{
    private WaveOutEvent? _output;
    private NoiseSampleProvider? _provider;
    private readonly object _lock = new();

    public AmbientNoiseType ActiveType { get; private set; } = AmbientNoiseType.Off;
    public bool IsPlaying => ActiveType != AmbientNoiseType.Off;

    public void SetNoise(AmbientNoiseType type, double volume)
    {
        lock (_lock)
        {
            ActiveType = type;
            if (type == AmbientNoiseType.Off)
            {
                StopLocked();
                return;
            }

            if (_provider is null || _output is null)
            {
                _provider = new NoiseSampleProvider(type, (float)Math.Clamp(volume, 0.0, 1.0));
                _output = new WaveOutEvent { DesiredLatency = 120 };
                _output.Init(_provider);
                _output.Play();
            }
            else
            {
                _provider.NoiseType = type;
                _provider.TargetGain = (float)Math.Clamp(volume, 0.0, 1.0);
                if (_output.PlaybackState != PlaybackState.Playing)
                    _output.Play();
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            ActiveType = AmbientNoiseType.Off;
            StopLocked();
        }
    }

    private void StopLocked()
    {
        if (_output is not null)
        {
            try { _output.Stop(); } catch { }
            try { _output.Dispose(); } catch { }
            _output = null;
        }
        _provider = null;
    }

    public void Dispose() => Stop();

    private sealed class NoiseSampleProvider : ISampleProvider
    {
        private const float SampleRate = 44100f;
        private readonly Random _rng = new();

        private float _b0L, _b1L, _b2L, _b3L, _b4L, _b5L, _b6L;
        private float _b0R, _b1R, _b2R, _b3R, _b4R, _b5R, _b6R;
        private float _brownL, _brownR;
        private float _smoothL, _smoothR;
        private float _lpL, _lpR;
        private float _dropEnvL, _dropEnvR;
        private float _crackleEnvL, _crackleEnvR;
        private float _prevWL, _prevWR;
        private double _phaseSec;
        private float _currentGain;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat((int)SampleRate, 2);
        public volatile AmbientNoiseType NoiseType;
        public volatile float TargetGain;

        public NoiseSampleProvider(AmbientNoiseType type, float gain)
        {
            NoiseType = type;
            TargetGain = gain;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            var mode = NoiseType;
            var target = TargetGain;
            const float fadeStep = 0.00004f;

            for (int i = 0; i < count; i += 2)
            {
                if (_currentGain < target) _currentGain = Math.Min(target, _currentGain + fadeStep);
                else if (_currentGain > target) _currentGain = Math.Max(target, _currentGain - fadeStep);

                var wL = (float)(_rng.NextDouble() * 2.0 - 1.0);
                var wR = (float)(_rng.NextDouble() * 2.0 - 1.0);
                _phaseSec += 1.0 / SampleRate;

                float sL, sR;
                switch (mode)
                {
                    case AmbientNoiseType.White:
                        _smoothL = _smoothL * 0.45f + wL * 0.55f;
                        _smoothR = _smoothR * 0.45f + wR * 0.55f;
                        sL = _smoothL * 0.35f;
                        sR = _smoothR * 0.35f;
                        break;

                    case AmbientNoiseType.Pink:
                        sL = FilterPink(wL, ref _b0L, ref _b1L, ref _b2L, ref _b3L, ref _b4L, ref _b5L, ref _b6L) * 0.09f;
                        sR = FilterPink(wR, ref _b0R, ref _b1R, ref _b2R, ref _b3R, ref _b4R, ref _b5R, ref _b6R) * 0.09f;
                        break;

                    case AmbientNoiseType.Brown:
                        _brownL = (_brownL + 0.024f * wL) / 1.024f;
                        _brownR = (_brownR + 0.024f * wR) / 1.024f;
                        sL = _brownL * 2.8f;
                        sR = _brownR * 2.8f;
                        break;

                    case AmbientNoiseType.Rain:
                        {
                            var pL = FilterPink(wL, ref _b0L, ref _b1L, ref _b2L, ref _b3L, ref _b4L, ref _b5L, ref _b6L) * 0.075f;
                            var pR = FilterPink(wR, ref _b0R, ref _b1R, ref _b2R, ref _b3R, ref _b4R, ref _b5R, ref _b6R) * 0.075f;
                            var breeze = 0.88f + 0.12f * (float)Math.Sin(_phaseSec * 0.35);

                            if (_rng.NextDouble() < 0.00055) _dropEnvL = (float)(0.25 + _rng.NextDouble() * 0.55);
                            if (_rng.NextDouble() < 0.00055) _dropEnvR = (float)(0.25 + _rng.NextDouble() * 0.55);
                            _dropEnvL *= 0.992f;
                            _dropEnvR *= 0.992f;

                            _lpL = _lpL * 0.72f + (pL * breeze + wL * _dropEnvL * 0.22f) * 0.28f;
                            _lpR = _lpR * 0.72f + (pR * breeze + wR * _dropEnvR * 0.22f) * 0.28f;
                            sL = pL * 0.55f * breeze + _lpL * 0.95f;
                            sR = pR * 0.55f * breeze + _lpR * 0.95f;
                            break;
                        }

                    case AmbientNoiseType.Ocean:
                        {
                            var waveA = 0.5f + 0.5f * (float)Math.Sin(_phaseSec * 0.68);
                            var waveB = 0.5f + 0.5f * (float)Math.Sin(_phaseSec * 0.43 + 1.4);
                            var swell = 0.22f + 0.78f * (waveA * 0.65f + waveB * 0.35f);
                            var panL = 0.78f + 0.22f * (float)Math.Sin(_phaseSec * 0.31);
                            var panR = 1.56f - panL;

                            var surfL = FilterPink(wL, ref _b0L, ref _b1L, ref _b2L, ref _b3L, ref _b4L, ref _b5L, ref _b6L) * 0.085f;
                            var surfR = FilterPink(wR, ref _b0R, ref _b1R, ref _b2R, ref _b3R, ref _b4R, ref _b5R, ref _b6R) * 0.085f;

                            var alpha = 0.08f + 0.42f * swell;
                            _lpL = _lpL * (1f - alpha) + surfL * alpha;
                            _lpR = _lpR * (1f - alpha) + surfR * alpha;
                            sL = _lpL * (0.45f + 1.15f * swell) * panL;
                            sR = _lpR * (0.45f + 1.15f * swell) * panR;
                            break;
                        }

                    case AmbientNoiseType.Fireplace:
                        {
                            _brownL = (_brownL + 0.016f * wL) / 1.016f;
                            _brownR = (_brownR + 0.016f * wR) / 1.016f;
                            var flutter = 0.78f + 0.22f * (float)Math.Sin(_phaseSec * 4.2 + Math.Sin(_phaseSec * 1.7));

                            if (_rng.NextDouble() < 0.00028) _crackleEnvL = (float)(0.45 + _rng.NextDouble() * 0.75);
                            if (_rng.NextDouble() < 0.00028) _crackleEnvR = (float)(0.45 + _rng.NextDouble() * 0.75);
                            _crackleEnvL *= 0.965f;
                            _crackleEnvR *= 0.965f;

                            var hpL = (wL - _prevWL) * 0.5f;
                            var hpR = (wR - _prevWR) * 0.5f;
                            sL = _brownL * 2.5f * flutter + hpL * _crackleEnvL * 0.65f;
                            sR = _brownR * 2.5f * flutter + hpR * _crackleEnvR * 0.65f;
                            break;
                        }

                    default:
                        sL = 0f;
                        sR = 0f;
                        break;
                }

                _prevWL = wL;
                _prevWR = wR;

                buffer[offset + i] = Math.Clamp(sL * _currentGain, -0.95f, 0.95f);
                if (i + 1 < count)
                    buffer[offset + i + 1] = Math.Clamp(sR * _currentGain, -0.95f, 0.95f);
            }

            return count;
        }

        private static float FilterPink(float white, ref float b0, ref float b1, ref float b2, ref float b3, ref float b4, ref float b5, ref float b6)
        {
            b0 = 0.99886f * b0 + white * 0.0555179f;
            b1 = 0.99332f * b1 + white * 0.0750759f;
            b2 = 0.96900f * b2 + white * 0.1538520f;
            b3 = 0.86650f * b3 + white * 0.3104856f;
            b4 = 0.55000f * b4 + white * 0.5329522f;
            b5 = -0.7616f * b5 - white * 0.0168980f;
            var pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362f;
            b6 = white * 0.115926f;
            return pink;
        }
    }
}
