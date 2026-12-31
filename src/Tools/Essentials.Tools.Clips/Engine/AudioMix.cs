namespace Essentials.Tools.Clips.Engine;

/// <summary>
/// Lines one sound source up with the clock that the video uses. Windows sends nothing at all
/// while a PC is silent, and every sound card runs slightly fast or slow. Without this, sound
/// slides away from the picture during a long recording.
/// </summary>
public sealed class AudioLane(double gain = 1)
{
    private const int Rate = AudioEncoder.Rate;
    private const int Capacity = Rate * 4;
    private const int JumpFrames = Rate * 8 / 100;   // a gap, not drift
    private const int DriftFrames = Rate * 5 / 1000;

    private readonly float[] _ring = new float[Capacity * 2];
    private readonly Lock _gate = new();
    private long _next = long.MinValue; // where the next sample belongs
    private long _read;                 // everything before this was mixed already
    private double _error;
    private float[] _resampled = [];

    public double Gain { get; set; } = gain;
    public float Peak { get; private set; }

    /// <summary>Interleaved stereo at 48 kHz. <paramref name="time"/> is when the first sample was heard.</summary>
    public void Write(double time, ReadOnlySpan<float> samples)
    {
        var frames = samples.Length / 2;
        if (frames == 0) return;
        lock (_gate)
        {
            var target = (long)Math.Round(time * Rate);
            var count = frames;
            if (_next == long.MinValue || Math.Abs(target - _next) > JumpFrames)
            {
                _next = target;
                _error = 0;
            }
            else
            {
                _error += (target - _next - _error) * 0.05;
                // Stretch by at most one sample in this block, which nobody can hear.
                if (Math.Abs(_error) > DriftFrames && frames >= 64)
                {
                    count = frames + Math.Sign(_error);
                    _error -= Math.Sign(_error);
                    samples = Stretch(samples, frames, count);
                }
            }
            var peak = 0f;
            for (var i = 0; i < count; i++)
            {
                var at = _next + i;
                if (at < _read || at >= _read + Capacity) continue;
                var slot = (int)(at % Capacity) * 2;
                _ring[slot] = samples[i * 2];
                _ring[slot + 1] = samples[i * 2 + 1];
                peak = Math.Max(peak, Math.Max(Math.Abs(samples[i * 2]), Math.Abs(samples[i * 2 + 1])));
            }
            Peak = Math.Max(peak, Peak * 0.9f);
            _next += count;
        }
    }

    private ReadOnlySpan<float> Stretch(ReadOnlySpan<float> samples, int from, int to)
    {
        if (_resampled.Length < to * 2) _resampled = new float[to * 2];
        var step = (from - 1.0) / (to - 1);
        for (var i = 0; i < to; i++)
        {
            var at = i * step;
            var a = Math.Min((int)at, from - 1);
            var b = Math.Min(a + 1, from - 1);
            var part = (float)(at - a);
            _resampled[i * 2] = samples[a * 2] + (samples[b * 2] - samples[a * 2]) * part;
            _resampled[i * 2 + 1] = samples[a * 2 + 1] + (samples[b * 2 + 1] - samples[a * 2 + 1]) * part;
        }
        return _resampled.AsSpan(0, to * 2);
    }

    /// <summary>Copies the samples from <paramref name="position"/> on, times the gain. Where nothing was heard it is silent.</summary>
    public void Read(long position, Span<float> target)
    {
        lock (_gate)
        {
            var frames = target.Length / 2;
            for (var i = 0; i < frames; i++)
            {
                var at = position + i;
                if (at < _read || at >= _read + Capacity) { target[i * 2] = target[i * 2 + 1] = 0; continue; }
                var slot = (int)(at % Capacity) * 2;
                target[i * 2] = _ring[slot] * (float)Gain;
                target[i * 2 + 1] = _ring[slot + 1] * (float)Gain;
                _ring[slot] = _ring[slot + 1] = 0;
            }
            _read = position + frames;
        }
    }

    /// <summary>Adds and keeps the result inside full scale. Quiet sound passes through untouched.</summary>
    public static void Mix(ReadOnlySpan<float> a, ReadOnlySpan<float> b, Span<float> target)
    {
        for (var i = 0; i < target.Length; i++) target[i] = Limit(a[i] + b[i]);
    }

    public static float Limit(float value)
    {
        const float knee = 0.8f;
        var size = Math.Abs(value);
        if (size <= knee) return value;
        var over = (size - knee) / (1 - knee);
        return Math.Sign(value) * (knee + (1 - knee) * MathF.Tanh(over));
    }
}
