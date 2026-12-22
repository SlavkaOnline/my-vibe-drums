namespace Drums.App;

/// <summary>Воспроизведение нот звуковым модулем установки.</summary>
public interface IModuleSound
{
    IReadOnlyList<MidiPort> List();

    PlayResult Play(string portId, ModuleNote note);
}

/// <param name="Channel">Канал от 1 до 16, как в инструкциях к модулям.</param>
public sealed record ModuleNote(int Channel, int Note, int Velocity);

public sealed record NoteSent;

public union PlayResult(NoteSent, PortNotFound, PortUnavailable);
