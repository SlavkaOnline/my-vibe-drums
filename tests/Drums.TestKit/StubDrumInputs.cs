using System.Collections.Immutable;
using Drums.App;

namespace Drums.TestKit;

/// <summary>Компьютер, к которому подключены установки с заданными именами.</summary>
public sealed class StubDrumInputs(IClock clock, params string[] ports) : IDrumInputs
{
    public string[] Ports { get; set; } = ports;

    public ImmutableList<ScriptedDrumInput> Connected { get; private set; } = [];

    public IReadOnlyList<MidiPort> List() => [.. Ports.Select(name => new MidiPort(name, name))];

    public InputConnection Connect(string portId)
    {
        if (!Ports.Contains(portId))
        {
            return new PortNotFound(portId);
        }

        var input = new ScriptedDrumInput(clock);
        Connected = Connected.Add(input);
        return new Connected(input);
    }
}
