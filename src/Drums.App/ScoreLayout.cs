using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Cross - тарелка или обод, EdgeCross - край тарелки, который урок требует явно.</summary>
public enum HeadShape { Oval, Cross, EdgeCross }

public enum RestValue { Bar, Quarter, Eighth, Sixteenth }

/// <param name="Note">Номер ноты в <see cref="Score.Notes"/>.</param>
/// <param name="Place">Место на стане, см. <see cref="Staff"/>.</param>
public sealed record Head(int Note, int Place, HeadShape Shape, Stroke Stroke, bool IsOpen);

/// <summary>Одновременные ноты на общем штиле.</summary>
/// <param name="Tick">От начала такта.</param>
/// <param name="Heads">Сверху вниз.</param>
/// <param name="Flags">Сколько рёбер или хвостов: 0 - четверть, 1 - восьмая, 2 - шестнадцатая.</param>
/// <param name="Beam">Ноты с одним номером соединены ребром. Нет у одиночных.</param>
public sealed record Chord(int Tick, ImmutableList<Head> Heads, int Flags, bool IsDotted, int? Beam);

public sealed record Rest(int Tick, RestValue Value);

/// <summary>Тройка над группой нот от одного места такта до другого.</summary>
public sealed record Triplet(int From, int To);

/// <summary>Голос: руки пишутся штилями вверх, ноги штилями вниз, у каждого свои паузы.</summary>
public sealed record Voice(ImmutableList<Chord> Chords, ImmutableList<Rest> Rests, ImmutableList<Triplet> Triplets)
{
    public static Voice Silent { get; } = new([], [], []);
}

/// <summary>Счёт вслух под нотами: «1 и 2 и», а между ними «+», если там играют.</summary>
public sealed record Count(int Tick, string Text);

/// <param name="Step">Расстояние между соседними местами сетки.</param>
public sealed record ScoreBar(int Step, Voice Hands, Voice Feet, ImmutableList<Count> Counts);

/// <summary>Место барабана на стане: 0 - верхняя линейка, дальше вниз через линейку и промежуток.</summary>
public static class Staff
{
    /// <summary>Добавочная линейка первого крэша. Второй крэш стоит над ней.</summary>
    public const int Top = -2;
    public const int Bottom = 9;

    public static ImmutableList<Drum> Drums { get; } =
        [Drum.Crash2, Drum.Crash, Drum.HiHat, Drum.Ride, Drum.Tom1, Drum.Tom2, Drum.Snare, Drum.FloorTom, Drum.Kick, Drum.HiHatPedal];

    public static bool IsLine(int place) => place is >= 0 and <= 8 && place % 2 == 0;

    public static int PlaceOf(Drum drum) => drum switch
    {
        Drum.Crash2 => -3,
        Drum.Crash => -2,
        Drum.HiHat => -1,
        Drum.Ride => 0,
        Drum.Tom1 => 1,
        Drum.Tom2 => 2,
        Drum.Snare => 3,
        Drum.FloorTom => 5,
        Drum.Kick => 7,
        _ => Bottom,
    };
}

/// <summary>Нотная запись урока без привязки к экрану. Интерфейс переводит её в клетки или пиксели.</summary>
public sealed record ScoreLayout(TimeSignature Time, ImmutableList<ScoreBar> Bars)
{
    private static readonly ImmutableList<int> StraightNotes = [18, 12, 9, 6, 3];
    private static readonly ImmutableList<int> TripletNotes = [18, 12, 8, 4, 2];
    private static readonly ImmutableList<int> StraightRests = [12, 6, 3];
    private static readonly ImmutableList<int> TripletRests = [12, 8, 4, 2];

    public static ScoreLayout Of(Lesson lesson)
    {
        var bars = ImmutableList.CreateBuilder<ScoreBar>();
        var firstNote = 0;
        foreach (var bar in lesson.Bars)
        {
            bars.Add(LayOut(bar, lesson.Time, firstNote));
            firstNote += bar.Notes.Count;
        }

        return new ScoreLayout(lesson.Time, bars.ToImmutable());
    }

    private static ScoreBar LayOut(Bar bar, TimeSignature time, int firstNote)
    {
        var step = Lesson.TicksPerWhole / (int)bar.Grid;
        var notes = bar.Notes.Select((note, index) => (note.Tick, IsFoot: IsFoot(note.Pad.Drum), Head: HeadOf(note, firstNote + index))).ToList();
        var hands = notes.Where(note => !note.IsFoot).Select(note => (note.Tick, note.Head)).ToList();
        var feet = notes.Where(note => note.IsFoot).Select(note => (note.Tick, note.Head)).ToList();
        return new ScoreBar(
            step,
            notes.Count == 0 ? Voice.Silent with { Rests = [new Rest(0, RestValue.Bar)] } : LayOut(hands, bar.Grid, time),
            LayOut(feet, bar.Grid, time),
            CountsOf(notes.ConvertAll(note => note.Tick), step, time));
    }

    private static bool IsFoot(Drum drum) => drum is Drum.Kick or Drum.HiHatPedal;

    /// <summary>Голос, который молчит весь такт, пауз не получает: играет другой.</summary>
    private static Voice LayOut(List<(int Tick, Head Head)> notes, Grid grid, TimeSignature time)
    {
        if (notes.Count == 0)
        {
            return Voice.Silent;
        }

        var heads = notes
            .GroupBy(note => note.Tick, note => note.Head)
            .ToImmutableSortedDictionary(chord => chord.Key, chord => chord.OrderBy(head => head.Place).ToImmutableList());
        var chords = new List<Chord>();
        var rests = ImmutableList.CreateBuilder<Rest>();
        var triplets = ImmutableList.CreateBuilder<Triplet>();

        // Длительности не переходят через границу доли: так видно, где начинается каждая.
        var beat = BeatOf(time);
        for (var from = 0; from < time.BarTicks; from += beat)
        {
            var to = Math.Min(from + beat, time.BarTicks);
            var starts = heads.Keys.Where(tick => tick >= from && tick < to).ToList();
            var isTriplet = grid is Grid.EighthTriplets or Grid.SixteenthTriplets && starts.Exists(tick => (tick - from) % 6 != 0);
            if (isTriplet)
            {
                triplets.Add(new Triplet(from, to));
            }

            AddRests(rests, from, starts.Count == 0 ? to : starts[0], isTriplet);
            var group = new List<Chord>();
            foreach (var (index, start) in starts.Index())
            {
                var end = index + 1 < starts.Count ? starts[index + 1] : to;
                var length = (isTriplet ? TripletNotes : StraightNotes).Find(value => value <= end - start);
                group.Add(new Chord(start, heads[start], FlagsOf(length), length is 9 or 18, Beam: null));
                AddRests(rests, start + length, end, isTriplet);
            }

            chords.AddRange(Join(group, from));
        }

        return new Voice(JoinHalves(chords, triplets, time), rests.ToImmutable(), triplets.ToImmutable());
    }

    // 6/8, 9/8 и 12/8 считаются группами по три восьмые.
    private static int BeatOf(TimeSignature time) => time is { Unit: 8 } && time.Beats % 3 == 0 ? 18 : 12;

    private static ImmutableList<Count> CountsOf(List<int> played, int step, TimeSignature time)
    {
        var counts = ImmutableList.CreateBuilder<Count>();
        var unit = Lesson.TicksPerWhole / time.Unit;
        for (var tick = 0; tick < time.BarTicks; tick += unit)
        {
            counts.Add(new Count(tick, $"{(tick / unit) + 1}"));
            if (time.Unit != 4 || 6 % step != 0)
            {
                continue;
            }

            foreach (var (offset, text) in ((int, string)[])[(3, "+"), (6, "и"), (9, "+")])
            {
                if (offset == 6 || played.Contains(tick + offset))
                {
                    counts.Add(new Count(tick + offset, text));
                }
            }
        }

        return counts.ToImmutable();
    }

    private static int FlagsOf(int length) => length switch { >= 8 and not 9 => 0, >= 4 => 1, _ => 2 };

    private static void AddRests(ImmutableList<Rest>.Builder rests, int from, int to, bool isTriplet)
    {
        while (from < to)
        {
            var length = (isTriplet ? TripletRests : StraightRests).Find(value => value <= to - from);
            rests.Add(new Rest(from, length switch { >= 8 => RestValue.Quarter, >= 4 => RestValue.Eighth, _ => RestValue.Sixteenth }));
            from += length;
        }
    }

    /// <summary>Соединяет ребром подряд идущие ноты короче четверти.</summary>
    private static IEnumerable<Chord> Join(List<Chord> group, int beam)
    {
        for (var i = 0; i < group.Count; i++)
        {
            var hasPrevious = i > 0 && group[i - 1].Flags > 0;
            var hasNext = i + 1 < group.Count && group[i + 1].Flags > 0;
            yield return group[i].Flags > 0 && (hasPrevious || hasNext) ? group[i] with { Beam = beam } : group[i];
        }
    }

    /// <summary>В 2/4 и 4/4 четыре восьмые подряд пишутся под одним ребром.</summary>
    private static ImmutableList<Chord> JoinHalves(List<Chord> chords, IEnumerable<Triplet> triplets, TimeSignature time)
    {
        if (time is not { Unit: 4, Beats: 2 or 4 })
        {
            return [.. chords];
        }

        var broken = triplets.Select(triplet => triplet.From / 24).ToHashSet();
        return [.. chords
            .GroupBy(chord => chord.Tick / 24)
            .SelectMany(half => half.Count() == 4 && half.All(chord => chord.Flags == 1) && !broken.Contains(half.Key)
                ? half.Select(chord => chord with { Beam = half.Key * 24 })
                : half)];
    }

    private static Head HeadOf(LessonNote note, int index)
    {
        var isCymbal = note.Pad.Drum is Drum.Crash or Drum.Crash2 or Drum.HiHat or Drum.HiHatPedal or Drum.Ride;
        var shape = isCymbal
            ? note.Pad.Zone is Zone.Edge ? HeadShape.EdgeCross : HeadShape.Cross
            : note.Pad.Zone is Zone.Rim ? HeadShape.Cross : HeadShape.Oval;
        return new Head(index, Staff.PlaceOf(note.Pad.Drum), shape, note.Stroke, note.Pad.Opening is Opening.Open);
    }
}
