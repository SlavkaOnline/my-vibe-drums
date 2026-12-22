using System.Collections.Concurrent;
using Drums.App;
using Drums.Core;

namespace Drums.Infrastructure;

/// <summary>
/// Ставит клики в нужные сэмплы звукового потока. Часы звуковой карты идут чуть иначе, чем
/// <see cref="IClock"/>, поэтому соответствие постоянно подправляется.
/// </summary>
public sealed class ClickMixer
{
    private const double SettleSeconds = 1;
    private const double JumpSeconds = 0.05;
    private const double WarmUpSeconds = 0.2;

    private readonly int _rate;
    private readonly float[][] _sounds;
    private readonly ConcurrentQueue<TimedClick> _incoming = new();
    private readonly Queue<TimedClick> _waiting = new();
    private long _rendered;
    private long _sinceJump;
    private double _origin;
    private float[]? _sound;
    private int _soundAt;
    private float _volume;
    private volatile bool _cancelled;

    public ClickMixer(int rate)
    {
        _rate = rate;
        _sounds = [Tone(1760, 1f), Tone(1175, 0.7f), Tone(880, 0.4f)];
    }

    /// <summary>Поток пошёл ровно, клики попадут точно в срок.</summary>
    public bool IsSteady => Volatile.Read(ref _sinceJump) > _rate * WarmUpSeconds;

    public void Schedule(TimedClick click) => _incoming.Enqueue(click);

    public void Cancel()
    {
        _incoming.Clear();
        _cancelled = true;
    }

    /// <summary>Заполняет буфер. Вызывается звуковым потоком, памяти не выделяет.</summary>
    public void Render(Span<float> buffer, int channels, TimeSpan now)
    {
        buffer.Clear();
        var frames = buffer.Length / channels;
        Follow(now.TotalSeconds, frames);

        if (_cancelled)
        {
            _cancelled = false;
            _waiting.Clear();
            _sound = null;
        }

        while (_incoming.TryDequeue(out var click))
        {
            _waiting.Enqueue(click);
        }

        for (var frame = 0; frame < frames; frame++)
        {
            if (_waiting.TryPeek(out var next) && FrameOf(next) <= _rendered + frame)
            {
                _waiting.Dequeue();
                _sound = _sounds[(int)next.Kind];
                _soundAt = 0;
                _volume = next.Volume / 100f;
            }

            if (_sound is null)
            {
                continue;
            }

            buffer.Slice(frame * channels, channels).Fill(_sound[_soundAt] * _volume);
            if (++_soundAt == _sound.Length)
            {
                _sound = null;
            }
        }

        _rendered += frames;
    }

    private double FrameOf(TimedClick click) => (click.At.TotalSeconds - _origin) * _rate;

    /// <summary>Уточняет, какому времени соответствует нулевой сэмпл.</summary>
    private void Follow(double now, int frames)
    {
        var measured = now - ((double)_rendered / _rate);
        var error = measured - _origin;
        if (_rendered == 0 || Math.Abs(error) > JumpSeconds)
        {
            _origin = measured;
            _sinceJump = 0;
        }
        else
        {
            // В начале карта забирает несколько буферов подряд, поэтому сразу верим последнему измерению.
            _origin += IsSteady ? error * Math.Min(1, frames / (_rate * SettleSeconds)) : error;
        }

        Volatile.Write(ref _sinceJump, _sinceJump + frames);
    }

    private float[] Tone(double frequency, float level)
    {
        var sound = new float[_rate * 40 / 1000];
        for (var i = 0; i < sound.Length; i++)
        {
            var seconds = (double)i / _rate;
            sound[i] = (float)(level * Math.Cos(2 * Math.PI * frequency * seconds) * Math.Exp(-seconds * 120));
        }

        return sound;
    }
}
