using System.Threading.Channels;
using Drums.App;
using Drums.Core;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

internal sealed class MidiDrumInput : IDrumInput
{
    private readonly Channel<DrumSignal> _signals =
        Channel.CreateUnbounded<DrumSignal>(new UnboundedChannelOptions { SingleReader = true });

    private readonly InputEndpoint _endpoint;
    private readonly IClock _clock;

    public MidiDrumInput(InputEndpoint endpoint, IClock clock)
    {
        _endpoint = endpoint;
        _clock = clock;
        Port = new MidiPort(endpoint.Id, endpoint.Name);

        EndpointsWatcher.Instance.EndpointRemoved += OnEndpointRemoved;
        _endpoint.EventReceived += OnEventReceived;
        try
        {
            _endpoint.StartEventsListening();
        }
        catch
        {
            Unsubscribe();
            throw;
        }
    }

    public MidiPort Port { get; }

    public ChannelReader<DrumSignal> Signals => _signals.Reader;

    public void Dispose()
    {
        Unsubscribe();
        _endpoint.Dispose();
        _signals.Writer.TryComplete();
    }

    private void Unsubscribe()
    {
        EndpointsWatcher.Instance.EndpointRemoved -= OnEndpointRemoved;
        _endpoint.EventReceived -= OnEventReceived;
    }

    private void OnEventReceived(object? sender, MidiEventReceivedEventArgs args)
    {
        // Отметку ставит система при получении события, поэтому задержка вызова обработчика вычитается.
        var age = TimeSpan.FromMicroseconds((_endpoint.GetCurrentTimestamp() - args.Timestamp) / 1000.0);
        if (Translate(args.Event, _clock.Now - age) is { } signal)
        {
            _signals.Writer.TryWrite(signal);
        }
    }

    private void OnEndpointRemoved(object? sender, EndpointAddedRemovedEventArgs args)
    {
        if (args.Endpoint is InputEndpoint removed && removed.Id == Port.Id)
        {
            _signals.Writer.TryWrite(new DeviceLost(_clock.Now));
            _signals.Writer.TryComplete();
        }
    }

    private static DrumSignal? Translate(MidiEvent midiEvent, TimeSpan at) => midiEvent switch
    {
        // Нулевая сила по стандарту MIDI означает отпускание ноты.
        NoteOnEvent { Velocity: var velocity } when velocity == 0 => null,
        NoteOffEvent or ActiveSensingEvent or TimingClockEvent => null,
        NoteOnEvent e => new NoteStruck(at, e.Channel + 1, e.NoteNumber, e.Velocity),
        ControlChangeEvent e => new ControlMoved(at, e.Channel + 1, e.ControlNumber, e.ControlValue),
        NoteAftertouchEvent e => new PadPressed(at, e.Channel + 1, e.NoteNumber, e.AftertouchValue),
        _ => new OtherMidi(at, midiEvent.ToString() ?? midiEvent.EventType.ToString()),
    };
}
