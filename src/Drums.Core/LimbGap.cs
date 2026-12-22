using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>Насколько дружно сыграны нога и рука там, где в нотах они вместе.</summary>
/// <param name="Total">Сколько раз сыграны обе ноты. Пропуски сюда не входят, они считаются ошибками.</param>
/// <param name="Together">Сколько раз удары слились в один звук.</param>
/// <param name="MeanGap">Насколько нога позже руки в среднем. Минус - раньше.</param>
public sealed record LimbGap(Drum Foot, Drum Hand, int Total, int Together, TimeSpan MeanGap)
{
    // При большем расхождении слышно уже два удара. От уровня точности это не зависит.
    private static readonly TimeSpan OneSound = TimeSpan.FromMilliseconds(30);

    /// <summary>По парам барабанов, самые недружные первыми.</summary>
    public static ImmutableList<LimbGap> Of(IEnumerable<Score> scores) =>
    [
        .. scores
            .SelectMany(score => score.Notes.GroupBy(note => note.Tick))
            .SelectMany(Pairs)
            .GroupBy(pair => (pair.Foot, pair.Hand))
            .Select(pairs => new LimbGap(
                pairs.Key.Foot,
                pairs.Key.Hand,
                pairs.Count(),
                pairs.Count(pair => pair.Gap.Duration() <= OneSound),
                TimeSpan.FromMilliseconds(pairs.Average(pair => pair.Gap.TotalMilliseconds))))
            .OrderBy(gap => (double)gap.Together / gap.Total)
            .ThenByDescending(gap => gap.MeanGap.Duration()),
    ];

    // Сравниваются удары между собой: если обе ноты ровно отстают от клика, они всё равно вместе.
    private static IEnumerable<(Drum Foot, Drum Hand, TimeSpan Gap)> Pairs(IEnumerable<ScoredNote> beat)
    {
        var played = beat.Select(note => (note.Note.Pad.Drum, Hit: note.Result is NoteHit hit ? hit : null)).ToList();
        return
            from foot in played
            where IsFoot(foot.Drum) && foot.Hit is not null
            from hand in played
            where !IsFoot(hand.Drum) && hand.Hit is not null
            select (foot.Drum, hand.Drum, foot.Hit.Delta - hand.Hit.Delta);
    }

    private static bool IsFoot(Drum drum) => drum is Drum.Kick or Drum.HiHatPedal;
}
