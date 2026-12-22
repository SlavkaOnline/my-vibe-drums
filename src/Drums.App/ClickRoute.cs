using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Решает, куда пойдёт клик при данных настройках и подключённых устройствах.</summary>
public sealed class ClickRoute
{
    private readonly string? _kitAudio;

    public ClickRoute(IClickOutputs outputs, IModuleSound module, string? device)
    {
        Audio = [.. outputs.AudioOutputs()];

        var ports = module.List();
        Port = device is not null
            ? KitNames.Closest(ports, port => port.Name, device)
            : ports.FirstOrDefault(port => KitNames.Closest(Audio, output => output.Name, port.Name) is not null)
                ?? (ports.Count == 1 ? ports[0] : null);
        _kitAudio = (device ?? Port?.Name) is { } kit ? KitNames.Closest(Audio, output => output.Name, kit)?.Name : null;
    }

    public ImmutableList<AudioOutput> Audio { get; }

    /// <summary>MIDI-выход установки.</summary>
    public MidiPort? Port { get; }

    public string? AudioName(MetronomeSettings settings) =>
        settings.AudioOutput ?? _kitAudio ?? (Audio.Find(output => output.IsDefault) ?? Audio.FirstOrDefault())?.Name;

    public ClickTarget? Target(MetronomeSettings settings, ModuleNote? click) => settings.Source switch
    {
        ClickSource.Module => Port is not null && click is not null ? new ModuleClick(Port.Id, click) : null,
        _ => AudioName(settings) is { } name ? new AudioClick(name) : null,
    };

    /// <summary>У каждого выхода своя задержка, поэтому поправка хранится под его именем.</summary>
    public static string LatencyKey(ClickTarget target) => target switch
    {
        AudioClick audio => audio.Output,
        ModuleClick => "MIDI",
    };
}
