using Drums.App;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

public sealed class MidiDrumInputs(IClock clock) : IDrumInputs
{
    public IReadOnlyList<MidiPort> List() =>
        [.. InputEndpoint.GetAll().Select(endpoint => new MidiPort(endpoint.Id, endpoint.Name))];

    public InputConnection Connect(string portId)
    {
        var endpoint = InputEndpoint.GetAll().FirstOrDefault(candidate => candidate.Id == portId);
        if (endpoint is null)
        {
            return new PortNotFound(portId);
        }

        try
        {
            return new Connected(new MidiDrumInput(endpoint, clock));
        }
        catch (MidiException error)
        {
            endpoint.Dispose();
            return new PortUnavailable(portId, error.Message);
        }
    }
}
