using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>Один проход повторяемых тактов.</summary>
/// <param name="Number">С нуля.</param>
/// <param name="IsComplete">Сыгран до конца, а не прерван остановкой.</param>
/// <param name="IsJoined">Начат сразу после прошлого, без отсчёта между ними.</param>
/// <param name="Score">Только ноты повторяемых тактов.</param>
public sealed record PassResult(int Number, int Tempo, bool IsComplete, bool IsJoined, Score Score)
{
    public ScoreSummary Summary { get; } = ScoreSummary.Of(Score);
}

/// <summary>Как сыгран переход из конца повторяемых тактов к началу.</summary>
/// <param name="Clean">Последние и первые ноты сыграны, и паузы между ними нет.</param>
/// <param name="MeanGap">Лишняя пауза перед первой долей. Минус - игрок начинает раньше. Нет, если ни разу не удалось измерить.</param>
public sealed record SeamSummary(int Total, int Clean, TimeSpan? MeanGap)
{
    public static SeamSummary Of(IReadOnlyList<PassResult> passes)
    {
        var total = 0;
        var clean = 0;
        var gaps = new List<double>();
        foreach (var (before, after) in passes.Zip(passes.Skip(1)))
        {
            var ending = At(before.Score, first: false);
            var beginning = At(after.Score, first: true);
            if (!after.IsJoined || beginning.IsEmpty || beginning.Exists(note => note.Result is Pending))
            {
                continue;
            }

            total++;
            if (MeanDelta(ending) is { } last && MeanDelta(beginning) is { } first)
            {
                // Важна именно пауза: если игрок ровно отстаёт на обеих нотах, переход чистый.
                gaps.Add(first - last);
                var isWhole = ending.Concat(beginning).All(note => note.Result is NoteHit);
                clean += isWhole && Math.Abs(first - last) <= after.Score.Windows.Perfect.TotalMilliseconds ? 1 : 0;
            }
        }

        return new SeamSummary(total, clean, gaps.Count == 0 ? null : TimeSpan.FromMilliseconds(gaps.Average()));
    }

    private static ImmutableList<ScoredNote> At(Score score, bool first)
    {
        if (score.Notes.IsEmpty)
        {
            return [];
        }

        var tick = first ? score.Notes[0].Tick : score.Notes[^1].Tick;
        return score.Notes.FindAll(note => note.Tick == tick);
    }

    private static double? MeanDelta(ImmutableList<ScoredNote> notes)
    {
        var deltas = notes.Select(note => note.Result is NoteHit hit ? hit.Delta.TotalMilliseconds : (double?)null).OfType<double>().ToList();
        return deltas.Count == 0 ? null : deltas.Average();
    }
}
