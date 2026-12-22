using System.Threading.Channels;
using Drums.App;
using Drums.Core;

namespace Drums.TestKit;

/// <summary>Установка, на которой играет тест.</summary>
public sealed class ScriptedDrumInput(IClock clock) : IDrumInput
{
    private readonly Channel<DrumSignal> _signals = Channel.CreateUnbounded<DrumSignal>();

    public MidiPort Port { get; } = new("scripted", "Тестовая установка");

    public ChannelReader<DrumSignal> Signals => _signals.Reader;

    public void Strike(int note, int velocity = 100) =>
        _signals.Writer.TryWrite(new NoteStruck(clock.Now, 10, note, velocity));

    public void MovePedal(int value, int controller = 4) =>
        _signals.Writer.TryWrite(new ControlMoved(clock.Now, 10, controller, value));

    public void Unplug()
    {
        _signals.Writer.TryWrite(new DeviceLost(clock.Now));
        _signals.Writer.TryComplete();
    }

    public void Dispose() => _signals.Writer.TryComplete();
}
