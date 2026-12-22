using Drums.App;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

internal static class MidiPorts
{
    /// <summary>Устройство могут выдернуть, пока читается его имя. Такое в список не попадает.</summary>
    public static IReadOnlyList<MidiPort> Of(IEnumerable<MidiEndpoint> endpoints) =>
        [.. endpoints.Select(Read).OfType<MidiPort>()];

    private static MidiPort? Read(MidiEndpoint endpoint)
    {
        try
        {
            return new MidiPort(endpoint.Id, endpoint.Name);
        }
        catch (MidiException)
        {
            return null;
        }
    }
}
