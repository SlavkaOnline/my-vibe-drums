using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>Пороги ложных срабатываний. Ноль выключает порог.</summary>
/// <param name="MinVelocity">Удары слабее этой силы не учитываются.</param>
/// <param name="RetriggerMs">Повторы той же зоны раньше этого времени не учитываются. Ноль выключает и защиту от отскока.</param>
public sealed record FilterSettings(int MinVelocity, int RetriggerMs)
{
    // 30 мс короче самых быстрых повторов одной зоны, которые играют руками.
    public static FilterSettings Default { get; } = new(0, 30);
}

public sealed record HitPassed;

public sealed record HitTooQuiet;

public sealed record HitRepeated;

public union FilterVerdict(HitPassed, HitTooQuiet, HitRepeated);

/// <summary>Отсеивает слабые и двойные срабатывания, в том числе отскок колотушки или палочки. Помнит последний засчитанный удар каждой зоны.</summary>
public sealed record HitFilter(FilterSettings Settings, ImmutableDictionary<Recognition, NoteStruck> LastPassed)
{
    // На DM-310 отскок приходит через 40-80 мс и примерно вдвое слабее удара.
    private static readonly TimeSpan ReboundTime = TimeSpan.FromMilliseconds(100);
    private const double ReboundStrength = 0.6;

    public static HitFilter Start(FilterSettings settings) =>
        new(settings, ImmutableDictionary<Recognition, NoteStruck>.Empty);

    public (HitFilter Next, FilterVerdict Verdict) Check(NoteStruck hit, Recognition recognized)
    {
        if (hit.Velocity < Settings.MinVelocity)
        {
            return (this, new HitTooQuiet());
        }

        // Открытие хай-хэта не делает зону другой.
        Recognition zone = recognized is KnownPad known
            ? new KnownPad(known.Pad with { Opening = Opening.None })
            : recognized;
        if (LastPassed.TryGetValue(zone, out var last) && IsRepeat(last, hit))
        {
            return (this, new HitRepeated());
        }

        return (this with { LastPassed = LastPassed.SetItem(zone, hit) }, new HitPassed());
    }

    private bool IsRepeat(NoteStruck last, NoteStruck hit)
    {
        var gap = hit.At - last.At;
        return Settings.RetriggerMs > 0
            && (gap < TimeSpan.FromMilliseconds(Settings.RetriggerMs) || (gap < ReboundTime && hit.Velocity < last.Velocity * ReboundStrength));
    }
}
