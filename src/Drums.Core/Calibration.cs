using System.Collections.Immutable;

namespace Drums.Core;

public sealed record NeedMoreHits(int Left);

/// <param name="Latency">На сколько удары в среднем запаздывают относительно клика.</param>
public sealed record LatencyFound(TimeSpan Latency, TimeSpan Spread);

public sealed record TooUneven(TimeSpan Spread);

public union CalibrationResult(NeedMoreHits, LatencyFound, TooUneven);

/// <summary>Определяет задержку по ударам под ровный клик.</summary>
public sealed record Calibration(ImmutableList<TimeSpan> Deltas)
{
    public const int HitsNeeded = 16;
    private const int WarmUpHits = 4;
    private static readonly TimeSpan MaxSpread = TimeSpan.FromMilliseconds(25);

    public static Calibration Empty { get; } = new(ImmutableList<TimeSpan>.Empty);

    /// <summary>Первые удары не учитываются: игрок ещё входит в темп.</summary>
    public CalibrationResult Result
    {
        get
        {
            var left = WarmUpHits + HitsNeeded - Deltas.Count;
            if (left > 0)
            {
                return new NeedMoreHits(left);
            }

            var counted = Deltas.Skip(WarmUpHits).ToList();
            var median = Median(counted);
            var spread = Median(counted.ConvertAll(delta => (delta - median).Duration()));
            return spread > MaxSpread ? new TooUneven(spread) : new LatencyFound(median, spread);
        }
    }

    public Calibration Add(TimeSpan delta) => new(Deltas.Add(delta));

    // Медиана, а не среднее: один случайный удар не должен менять поправку.
    private static TimeSpan Median(List<TimeSpan> values)
    {
        var sorted = values.Order().ToList();
        return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2;
    }
}
