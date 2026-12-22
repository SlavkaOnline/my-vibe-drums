using System.Collections.Immutable;

namespace Drums.App;

/// <summary>Воспроизведение нот звуковым модулем установки.</summary>
public interface IModuleSound
{
    IReadOnlyList<MidiPort> List();

    PlayResult Play(string portId, ModuleNote note);
}

/// <param name="Channel">Канал от 1 до 16, как в инструкциях к модулям.</param>
public sealed record ModuleNote(int Channel, int Note, int Velocity)
{
    /// <summary>Ноты, которые стоит попробовать для клика: брусок, обод, колокольчик, хай-хэт.</summary>
    public static ImmutableList<ModuleNote> ClickCandidates { get; } =
        [new(10, 76, 110), new(10, 77, 110), new(10, 37, 110), new(10, 56, 110), new(10, 42, 110)];
}

public sealed record NoteSent;

public union PlayResult(NoteSent, PortNotFound, PortUnavailable);
