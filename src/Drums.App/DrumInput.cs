using System.Threading.Channels;
using Drums.Core;

namespace Drums.App;

public sealed record MidiPort(string Id, string Name);

public interface IDrumInputs
{
    IReadOnlyList<MidiPort> List();

    InputConnection Connect(string portId);
}

/// <summary>Открытое соединение с установкой.</summary>
public interface IDrumInput : IDisposable
{
    MidiPort Port { get; }

    /// <summary>Сигналы по порядку. Завершается при отключении или закрытии.</summary>
    ChannelReader<DrumSignal> Signals { get; }
}

public sealed record Connected(IDrumInput Input);

public sealed record PortNotFound(string PortId);

public sealed record PortUnavailable(string PortId, string Reason);

public union InputConnection(Connected, PortNotFound, PortUnavailable);
