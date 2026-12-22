using Drums.App;
using Drums.Core;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

/// <summary>Отправляет ноты модулю точно в срок из отдельного потока.</summary>
internal sealed class MidiClickOutput : IClickOutput
{
    // Ожидание системы неточно, поэтому последний отрезок поток не спит.
    private static readonly TimeSpan Awake = TimeSpan.FromMilliseconds(2);

    private readonly object _gate = new();
    private readonly Queue<TimedClick> _clicks = new();
    private readonly IClock _clock;
    private readonly OutputEndpoint _endpoint;
    private readonly ModuleNote _note;
    private readonly Thread _thread;
    private bool _closed;
    private volatile string? _problem;

    public MidiClickOutput(IClock clock, OutputEndpoint endpoint, ModuleNote note)
    {
        (_clock, _endpoint, _note) = (clock, endpoint, note);
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Клик" };
        _thread.Start();
    }

    public string? Problem => _problem;

    public void Schedule(TimedClick click)
    {
        lock (_gate)
        {
            _clicks.Enqueue(click);
            Monitor.Pulse(_gate);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _clicks.Clear();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            Monitor.Pulse(_gate);
        }

        _thread.Join();
        _endpoint.Dispose();
    }

    private void Run()
    {
        while (Next() is { } click)
        {
            while (_clock.Now < click.At)
            {
                Thread.SpinWait(50);
            }

            Send(click);
        }
    }

    private TimedClick? Next()
    {
        lock (_gate)
        {
            while (!_closed)
            {
                if (!_clicks.TryPeek(out var click))
                {
                    Monitor.Wait(_gate);
                }
                else if (click.At - _clock.Now is var left && left > Awake)
                {
                    Monitor.Wait(_gate, left - Awake);
                }
                else
                {
                    return _clicks.Dequeue();
                }
            }

            return null;
        }
    }

    private void Send(TimedClick click)
    {
        var strength = click.Kind switch { ClickKind.Accent => 1.0, ClickKind.Beat => 0.7, _ => 0.45 };
        var velocity = (int)Math.Round(127 * strength * click.Volume / 100);
        if (velocity == 0 || _problem is not null)
        {
            return;
        }

        var channel = (FourBitNumber)(_note.Channel - 1);
        var number = (SevenBitNumber)_note.Note;
        try
        {
            _endpoint.SendEvent(new NoteOnEvent(number, (SevenBitNumber)velocity) { Channel = channel });
            _endpoint.SendEvent(new NoteOffEvent(number, SevenBitNumber.MinValue) { Channel = channel });
        }
        catch (MidiException error)
        {
            _problem = $"Модуль перестал принимать клик: {error.Message}";
        }
    }
}
