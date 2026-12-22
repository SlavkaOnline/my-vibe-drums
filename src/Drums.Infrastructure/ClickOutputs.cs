using Drums.App;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.Infrastructure;

public sealed class ClickOutputs(IClock clock) : IClickOutputs
{
    public IReadOnlyList<AudioOutput> AudioOutputs() => AudioClickOutput.List();

    public ClickOpening Open(ClickTarget target) => target switch
    {
        AudioClick audio => AudioClickOutput.Open(clock, audio.Output),
        ModuleClick module => OutputEndpoint.GetAll().FirstOrDefault(endpoint => endpoint.Id == module.PortId) is { } found
            ? new ClickReady(new MidiClickOutput(clock, found, module.Note))
            : new ClickUnavailable("Модуль отключён"),
    };
}
