namespace Drums.Core;

/// <param name="Notes">Ноты, время которых вышло. Не наступившие не считаются.</param>
/// <param name="Hits">Попадания: точные, ранние и поздние.</param>
/// <param name="MeanDelta">Среднее отклонение попаданий. Минус - игрок спешит.</param>
/// <param name="Spread">Разброс попаданий: чем меньше, тем ровнее игра.</param>
public sealed record ScoreSummary(int Notes, int Hits, int Perfect, int Early, int Late, int Extras, TimeSpan MeanDelta, TimeSpan Spread)
{
    /// <summary>Доля попаданий среди нот и лишних ударов. Нет, если ничего не сыграно.</summary>
    public double? SuccessPercent => Success(Hits, Notes, Extras);

    /// <summary>Доля точных среди попаданий.</summary>
    public double? RhythmPercent => Rhythm(Perfect, Hits);

    public static double? Success(int hits, int notes, int extras) => notes + extras == 0 ? null : 100.0 * hits / (notes + extras);

    public static double? Rhythm(int perfect, int hits) => hits == 0 ? null : 100.0 * perfect / hits;

    public static ScoreSummary Of(params IReadOnlyList<Score> scores)
    {
        var notes = scores.SelectMany(score => score.Notes).ToList();
        var hits = notes.Select(note => note.Result is NoteHit hit ? hit : null).OfType<NoteHit>().ToList();
        var deltas = hits.ConvertAll(hit => hit.Delta.TotalMilliseconds);
        var mean = deltas.Count == 0 ? 0 : deltas.Average();
        var spread = deltas.Count == 0 ? 0 : Math.Sqrt(deltas.Average(delta => (delta - mean) * (delta - mean)));
        return new ScoreSummary(
            notes.Count(note => note.Result is not Pending),
            hits.Count,
            hits.Count(hit => hit.Timing is Timing.Perfect),
            hits.Count(hit => hit.Timing is Timing.Early),
            hits.Count(hit => hit.Timing is Timing.Late),
            scores.Sum(score => score.Extras.Count),
            TimeSpan.FromMilliseconds(mean),
            TimeSpan.FromMilliseconds(spread));
    }
}
