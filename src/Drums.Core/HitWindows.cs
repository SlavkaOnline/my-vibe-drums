namespace Drums.Core;

public enum HitLevel { FirstSteps, Beginner, Medium, Strict }

/// <param name="Perfect">Отклонение, до которого удар точный.</param>
/// <param name="Good">Отклонение, до которого удар ранний или поздний. Дальше нота пропущена.</param>
public sealed record HitWindows(TimeSpan Perfect, TimeSpan Good)
{
    public static HitWindows Of(HitLevel level) => level switch
    {
        HitLevel.FirstSteps => FromMs(60, 160),
        HitLevel.Medium => FromMs(25, 50),
        HitLevel.Strict => FromMs(15, 35),
        _ => FromMs(35, 80),
    };

    private static HitWindows FromMs(int perfect, int good) =>
        new(TimeSpan.FromMilliseconds(perfect), TimeSpan.FromMilliseconds(good));
}
