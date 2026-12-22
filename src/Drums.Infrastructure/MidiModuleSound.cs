using Drums.App;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

public sealed class MidiModuleSound : IModuleSound
{
    public IReadOnlyList<MidiPort> List() =>
        [.. OutputEndpoint.GetAll().Select(endpoint => new MidiPort(endpoint.Id, endpoint.Name))];

    public PlayResult Play(string portId, ModuleNote note)
    {
        using var endpoint = OutputEndpoint.GetAll().FirstOrDefault(candidate => candidate.Id == portId);
        if (endpoint is null)
        {
            return new PortNotFound(portId);
        }

        var channel = (FourBitNumber)(note.Channel - 1);
        var number = (SevenBitNumber)note.Note;
        try
        {
            endpoint.SendEvent(new NoteOnEvent(number, (SevenBitNumber)note.Velocity) { Channel = channel });
            endpoint.SendEvent(new NoteOffEvent(number, SevenBitNumber.MinValue) { Channel = channel });
            return new NoteSent();
        }
        catch (MidiException error)
        {
            return new PortUnavailable(portId, error.Message);
        }
    }
}
