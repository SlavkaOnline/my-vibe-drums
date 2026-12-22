namespace Drums.Core;

/// <summary>Удар по пэду. <paramref name="At"/> - время по часам приложения.</summary>
public sealed record NoteStruck(TimeSpan At, int Channel, int Note, int Velocity);

/// <summary>Изменение контроллера, например положения педали хай-хэта.</summary>
public sealed record ControlMoved(TimeSpan At, int Channel, int Controller, int Value);

/// <summary>Нажатие на пэд после удара. Многие модули так сообщают, что тарелку зажали рукой.</summary>
public sealed record PadPressed(TimeSpan At, int Channel, int Note, int Pressure);

/// <summary>Событие, которое тренажёр не использует, но монитор показывает.</summary>
public sealed record OtherMidi(TimeSpan At, string Description);

/// <summary>Устройство отключено. Других сигналов после этого не будет.</summary>
public sealed record DeviceLost(TimeSpan At);

/// <summary>Всё, что может прийти от установки.</summary>
public union DrumSignal(NoteStruck, ControlMoved, PadPressed, OtherMidi, DeviceLost)
{
    public TimeSpan At => this switch
    {
        NoteStruck s => s.At,
        ControlMoved s => s.At,
        PadPressed s => s.At,
        OtherMidi s => s.At,
        DeviceLost s => s.At,
    };
}
