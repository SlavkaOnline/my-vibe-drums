using Drums.Core;

namespace Drums.Tui;

public static class DrumNames
{
    public static string Full(Pad pad) => Short(pad.Drum) + pad switch
    {
        { Opening: Opening.Open } => " открытый",
        { Opening: Opening.Closed } => " закрытый",
        { Zone: Zone.Rim } => ", обод",
        { Zone: Zone.Edge } => ", край",
        _ => "",
    };

    /// <summary>Подпись слева от стана, до восьми букв.</summary>
    public static string Short(Drum drum) => drum switch
    {
        Drum.Kick => "Бочка",
        Drum.Snare => "Малый",
        Drum.Tom1 => "Том 1",
        Drum.Tom2 => "Том 2",
        Drum.FloorTom => "Том 3",
        Drum.HiHat => "Хай-хэт",
        Drum.HiHatPedal => "Педаль",
        Drum.Crash => "Крэш",
        Drum.Crash2 => "Крэш 2",
        Drum.Ride => "Райд",
        _ => throw new ArgumentOutOfRangeException(nameof(drum)),
    };
}
