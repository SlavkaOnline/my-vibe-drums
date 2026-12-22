using System.Collections.Immutable;

namespace Drums.Core;

public sealed record MistakeCounts(int Missed, int WrongDrum, int WrongZone, int WrongOpening, int Extras);

/// <summary>Как сыграно одно место урока: такт или барабан.</summary>
public sealed record PlaceReport(int Notes, int Hits, int Extras)
{
    public int Mistakes => Notes - Hits + Extras;

    public double Percent => ScoreSummary.Success(Hits, Notes, Extras) ?? 100;
}

/// <summary>Разбор тренировки: где и какие были ошибки.</summary>
/// <param name="Bars">По номерам тактов с нуля.</param>
/// <param name="WorstBar">Такт, который стоит повторить отдельно. Нет, если ошибок мало или играли один такт.</param>
public sealed record PracticeReport(
    ScoreSummary Summary,
    MistakeCounts Mistakes,
    ImmutableSortedDictionary<int, PlaceReport> Bars,
    ImmutableSortedDictionary<Drum, PlaceReport> Drums,
    int? WorstBar)
{
    /// <summary>Рука и нога на одной доле. Пусто, если в уроке они нигде не сошлись.</summary>
    public ImmutableList<LimbGap> Limbs { get; init; } = [];

    /// <summary>Нет, если ударов подряд слишком мало.</summary>
    public Evenness? Evenness { get; init; }

    private const int EnoughMistakes = 2;
    private const double GoodPercent = 85;

    public static PracticeReport Of(TimeSignature time, IReadOnlyList<PassResult> passes)
    {
        var notes = passes.SelectMany(pass => pass.Score.Notes).Where(note => note.Result is not Pending).ToList();
        var extras = passes.SelectMany(pass => pass.Score.Extras).ToList();
        var bars = Places(notes, note => note.Tick / time.BarTicks, extras.Select(extra => Math.Max(0, (int)(extra.Tick / time.BarTicks))));
        var worst = bars.Where(bar => bar.Value.Mistakes >= EnoughMistakes && bar.Value.Percent < GoodPercent).OrderBy(bar => bar.Value.Percent).Take(1).ToList();
        return new PracticeReport(
            ScoreSummary.Of([.. passes.Select(pass => pass.Score)]),
            new MistakeCounts(
                notes.Count(note => note.Result is Missed),
                notes.Count(note => note.Result is WrongDrum),
                notes.Count(note => note.Result is WrongZone),
                notes.Count(note => note.Result is WrongOpening),
                extras.Count),
            bars,
            Places(notes, note => note.Note.Pad.Drum, extras.Select(extra => extra.Pad is KnownPad known ? known.Pad.Drum : (Drum?)null).OfType<Drum>()),
            bars.Count > 1 && worst is [var (bar, _)] ? bar : null)
        {
            Limbs = LimbGap.Of(passes.Select(pass => pass.Score)),
            Evenness = Evenness.Of(time, passes.Select(pass => pass.Score)),
        };
    }

    private static ImmutableSortedDictionary<TPlace, PlaceReport> Places<TPlace>(List<ScoredNote> notes, Func<ScoredNote, TPlace> placeOf, IEnumerable<TPlace> extras)
        where TPlace : notnull
    {
        var played = notes.ToLookup(placeOf);
        var odd = extras.CountBy(place => place).ToDictionary();
        return played.Select(place => place.Key).Union(odd.Keys).ToImmutableSortedDictionary(place => place, place => new PlaceReport(
            played[place].Count(), played[place].Count(note => note.Result is NoteHit), odd.GetValueOrDefault(place)));
    }
}
