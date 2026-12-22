namespace Drums.Core;

/// <summary>Сколько кликов приходится на четверть.</summary>
public enum ClickDivision { Quarters = 1, Eighths = 2, Triplets = 3, Sixteenths = 4 }

public enum ClickKind { Accent, Beat, Subdivision }

/// <param name="Tick">Место от начала первого такта, у отсчёта отрицательное.</param>
public sealed record Click(int Tick, ClickKind Kind);

/// <summary>Чередование тактов с кликом и без него.</summary>
/// <param name="Audible">Ноль - клик есть только на отсчёте.</param>
/// <param name="FirstBar">Такт, с которого идёт счёт. Первыми всегда звучат такты с кликом.</param>
public sealed record Muting(int Audible, int Silent, int FirstBar = 0)
{
    public const int MaxBars = 8;

    public bool Mutes(int bar) => bar >= FirstBar && (bar - FirstBar) % (Audible + Silent) >= Audible;
}

/// <summary>Рисунок клика. О темпе и времени не знает.</summary>
/// <param name="FirstBar">Такт, перед которым идёт отсчёт.</param>
/// <param name="EndBar">Такт, с которого клика уже нет. Без него клик бесконечный.</param>
public sealed record ClickTrack(
    TimeSignature Time,
    ClickDivision Division,
    bool Accent,
    int CountInBars = 0,
    Muting? Muting = null,
    int FirstBar = 0,
    int? EndBar = null)
{
    public int StartTick => (FirstBar - CountInBars) * Time.BarTicks;

    // В размерах на восьмые четверть не попадает в доли такта, поэтому реже восьмых клик не бывает.
    private int Step => Time.Unit == 8
        ? Lesson.TicksPerQuarter / (Division is ClickDivision.Sixteenths ? 4 : 2)
        : Lesson.TicksPerQuarter / (int)Division;

    // 6/8, 9/8 и 12/8 считаются группами по три восьмые.
    private int BeatTicks => Time is { Unit: 8 } && Time.Beats % 3 == 0
        ? 3 * Lesson.TicksPerWhole / 8
        : Lesson.TicksPerWhole / Time.Unit;

    /// <summary>Клики от <paramref name="from"/> включительно до <paramref name="to"/>, не включая его.</summary>
    public IEnumerable<Click> Between(double from, double to)
    {
        for (var bar = (int)Math.Floor(Math.Max(from, StartTick) / Time.BarTicks); bar * Time.BarTicks < to && !(bar >= EndBar); bar++)
        {
            if (bar >= FirstBar && Muting?.Mutes(bar) is true)
            {
                continue;
            }

            for (var tick = 0; tick < Time.BarTicks; tick += Step)
            {
                var place = (bar * Time.BarTicks) + tick;
                if (place >= from && place < to)
                {
                    yield return new Click(place, KindOf(tick));
                }
            }
        }
    }

    private ClickKind KindOf(int tick) =>
        tick == 0 && Accent ? ClickKind.Accent
        : tick % BeatTicks == 0 ? ClickKind.Beat
        : ClickKind.Subdivision;
}
