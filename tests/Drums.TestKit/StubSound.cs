using System.Collections.Immutable;
using Drums.App;

namespace Drums.TestKit;

/// <summary>Компьютер с заданными звуковыми выходами.</summary>
public sealed class StubClickOutputs(IClock clock, params string[] names) : IClickOutputs
{
    public ImmutableList<(ClickTarget Target, RecordingClickOutput Output)> Opened { get; private set; } = [];

    public IReadOnlyList<AudioOutput> AudioOutputs() => [.. names.Select((name, index) => new AudioOutput(name, index == 0))];

    public ClickOpening Open(ClickTarget target)
    {
        var output = new RecordingClickOutput(clock);
        Opened = Opened.Add((target, output));
        return new ClickReady(output);
    }
}

public sealed class StubModule(params string[] ports) : IModuleSound
{
    public IReadOnlyList<MidiPort> List() => [.. ports.Select(name => new MidiPort(name, name))];

    public PlayResult Play(string portId, ModuleNote note) =>
        ports.Contains(portId) ? new NoteSent() : new PortNotFound(portId);
}
