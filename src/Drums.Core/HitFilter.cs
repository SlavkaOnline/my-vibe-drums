using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>Пороги ложных срабатываний. Ноль выключает порог.</summary>
/// <param name="MinVelocity">Удары слабее этой силы не учитываются.</param>
/// <param name="RetriggerMs">Повторы той же зоны раньше этого времени не учитываются.</param>
public sealed record FilterSettings(int MinVelocity, int RetriggerMs)
{
    // 30 мс короче самых быстрых повторов одной зоны, которые играют руками.
    public static FilterSettings Default { get; } = new(0, 30);
}

public sealed record HitPassed;

public sealed record HitTooQuiet;

public sealed record HitRepeated;

public union FilterVerdict(HitPassed, HitTooQuiet, HitRepeated);

/// <summary>Отсеивает слабые и двойные срабатывания. Помнит последний засчитанный удар каждой зоны.</summary>
public sealed record HitFilter(FilterSettings Settings, ImmutableDictionary<Recognition, TimeSpan> LastPassed)
{
    public static HitFilter Start(FilterSettings settings) =>
        new(settings, ImmutableDictionary<Recognition, TimeSpan>.Empty);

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
        if (LastPassed.TryGetValue(zone, out var last) && hit.At - last < TimeSpan.FromMilliseconds(Settings.RetriggerMs))
        {
            return (this, new HitRepeated());
        }

        return (this with { LastPassed = LastPassed.SetItem(zone, hit.At) }, new HitPassed());
    }
}
