namespace Drums.Core;

/// <summary>Насколько ровны промежутки между соседними ударами. От клика не зависит: игрок, который ровно отстаёт, играет ровно.</summary>
/// <param name="Gaps">Сколько промежутков измерено.</param>
/// <param name="MeanError">На сколько промежуток в среднем длиннее или короче нужного.</param>
/// <param name="DriftPerBar">На сколько игрок уходит за такт. Минус - ускоряется.</param>
public sealed record Evenness(int Gaps, TimeSpan MeanError, TimeSpan DriftPerBar)
{
    // По двум-трём ударам судить рано.
    private const int Enough = 6;

    /// <summary>Нет, если ударов подряд мало.</summary>
    public static Evenness? Of(TimeSignature time, IEnumerable<Score> scores)
    {
        var errors = new List<double>();
        var ticks = 0;
        foreach (var score in scores)
        {
            var beats = score.Notes.GroupBy(note => note.Tick).Select(beat => (
                Tick: beat.Key,
                Deltas: beat.Select(note => note.Result is NoteHit hit ? hit.Delta.TotalMilliseconds : (double?)null).OfType<double>().ToList())).ToList();
            foreach (var (before, after) in beats.Zip(beats.Skip(1)))
            {
                // Через пропущенную долю промежуток уже другой.
                if (before.Deltas.Count > 0 && after.Deltas.Count > 0)
                {
                    errors.Add(after.Deltas.Average() - before.Deltas.Average());
                    ticks += after.Tick - before.Tick;
                }
            }
        }

        return errors.Count < Enough ? null : new Evenness(
            errors.Count,
            TimeSpan.FromMilliseconds(errors.Average(Math.Abs)),
            TimeSpan.FromMilliseconds(errors.Sum() * time.BarTicks / ticks));
    }
}
