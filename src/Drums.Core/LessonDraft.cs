using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>Удар до выравнивания по сетке.</summary>
/// <param name="Tick">Место от начала первого такта, <see cref="Lesson.TicksPerQuarter"/> на четверть.</param>
public sealed record CapturedNote(double Tick, int Note, int Velocity);

public sealed record CapturedPart(string Name, ImmutableList<CapturedNote> Notes);

/// <summary>Сырой материал урока: запись с установки или партия из файла.</summary>
/// <param name="Map">Какая нота какой барабан.</param>
/// <param name="Bars">Сколько тактов записывали. У файла нет: длину задаёт последняя нота.</param>
/// <param name="Losses">Что потеряно ещё при чтении.</param>
public sealed record Take(
    string Title, int Tempo, TimeSignature Time, ImmutableList<CapturedPart> Parts, DrumKit Map, int? Bars, ImmutableList<DraftLoss> Losses)
{
    public bool IsRecorded => Bars is not null;
}

public sealed record SkippedNote(int Note, int Hits);

/// <summary>Удары, которые в файле стояли заметно мимо сетки.</summary>
public sealed record MovedHits(int Count);

/// <summary>Удары одного барабана, попавшие на одну долю.</summary>
public sealed record MergedHits(int Count);

/// <summary>Удары, которые ближе к такту за концом записи.</summary>
public sealed record HitsAfterEnd(int Count);

public sealed record BarsCut(int Kept);

/// <summary>В файле меняется темп, взят начальный.</summary>
public sealed record TempoChanges;

public sealed record TempoLimited(double From, int To);

public sealed record TimeChanges(TimeSignature Used);

/// <summary>Разная сила ударов не переносится.</summary>
public sealed record StrengthLost;

public union DraftLoss(SkippedNote, MovedHits, MergedHits, HitsAfterEnd, BarsCut, TempoChanges, TempoLimited, TimeChanges, StrengthLost);

/// <summary>Урок до сохранения. Исходные удары не меняются, поэтому сетку можно выбирать сколько угодно раз.</summary>
/// <param name="Part">Номер партии.</param>
/// <param name="Grid">Нет - каждый такт подбирает сетку сам.</param>
/// <param name="KeepsZones">Обод и край остаются в нотах обязательными.</param>
public sealed record LessonDraft(Take Take, string Title, int Part, Grid? Grid, bool KeepsZones, DrumKit Map)
{
    // Двадцать четвёртая доля четверти: мельче отличаются разве что округления в файле.
    private const double Exact = 0.5;

    public static LessonDraft Of(Take take) =>
        new(take, take.Title, 0, take.IsRecorded ? Core.Grid.Eighths : null, KeepsZones: !take.IsRecorded, take.Map);

    public static ImmutableList<Grid> GridsFor(TimeSignature time) =>
        [.. Enum.GetValues<Grid>().Where(grid => time.Beats * (int)grid % time.Unit == 0)];

    /// <summary>Имя файла и идентификатор из названия.</summary>
    public static string IdOf(string title)
    {
        var words = string.Concat(title.ToLowerInvariant().Select(symbol => char.IsLetterOrDigit(symbol) ? symbol : ' '))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? "lesson" : string.Join('-', words);
    }

    public (Lesson Lesson, ImmutableList<DraftLoss> Losses) Build()
    {
        var time = Take.Time;
        var losses = Take.Losses.ToBuilder();
        var source = Take.Parts[Part].Notes;
        losses.AddRange(source
            .Where(note => Map.Recognize(note.Note) is UnknownNote)
            .CountBy(note => note.Note)
            .OrderBy(note => note.Key)
            .Select(note => (DraftLoss)new SkippedNote(note.Key, note.Value)));

        var grids = new Dictionary<int, Grid>();
        var placed = new List<(int Tick, double Moved, Pad Pad)>();
        var known = source
            .OrderBy(note => note.Tick)
            .Select(note => (note.Tick, Pad: Map.Recognize(note.Note) is KnownPad found ? Written(found.Pad) : null))
            .Where(note => note.Pad is not null);
        foreach (var bar in known.GroupBy(note => (int)Math.Floor((note.Tick + Exact) / time.BarTicks)))
        {
            var start = bar.Key * time.BarTicks;
            var grid = Grid ?? Fitting(time, [.. bar.Select(note => note.Tick - start)]);
            grids[bar.Key] = grid;
            foreach (var (tick, pad) in bar)
            {
                var place = start + Nearest(tick - start, grid);
                placed.Add((place, Math.Abs(tick - place), pad!));
            }
        }

        // Удар до начала - это стук на отсчёте.
        placed.RemoveAll(note => note.Tick < 0);
        var needed = placed.Count == 0 ? 1 : (placed.Max(note => note.Tick) / time.BarTicks) + 1;
        var bars = Take.Bars ?? Math.Min(needed, LessonFormat.MaxBars);
        var outside = placed.RemoveAll(note => note.Tick >= bars * time.BarTicks);
        var moved = placed.Count(note => note.Moved > Exact);
        if (moved > 0 && !Take.IsRecorded)
        {
            losses.Add(new MovedHits(moved));
        }

        var single = placed.DistinctBy(note => (note.Tick, note.Pad.Drum)).ToList();
        if (single.Count < placed.Count)
        {
            losses.Add(new MergedHits(placed.Count - single.Count));
        }

        if (outside > 0)
        {
            losses.Add(Take.IsRecorded ? new HitsAfterEnd(outside) : new BarsCut(bars));
        }

        if (!Take.IsRecorded && source.Select(note => note.Velocity).Distinct().Count() > 1)
        {
            losses.Add(new StrengthLost());
        }

        var notes = single.ToLookup(note => note.Tick / time.BarTicks);
        return (
            new Lesson(IdOf(Title), Title.Trim(), Take.Tempo, time, StrictZones: false, new Own(),
            [
                .. Enumerable.Range(0, bars).Select(bar => new Bar(
                    Grid ?? grids.GetValueOrDefault(bar, Core.Grid.Eighths),
                    [
                        .. notes[bar]
                            .Select(note => new LessonNote(note.Tick % time.BarTicks, note.Pad, Stroke.Normal, note.Pad.Zone is not Zone.Main))
                            .OrderBy(note => note.Tick).ThenBy(note => LessonFormat.RowOf(note.Pad.Drum)),
                    ])),
            ]),
            losses.ToImmutable());
    }

    private Pad Written(Pad pad) => new(
        pad.Drum,
        KeepsZones ? pad.Zone : Zone.Main,
        pad.Drum is Drum.HiHat ? (pad.Opening is Opening.Open ? Opening.Open : Opening.Closed) : Opening.None);

    private static int Nearest(double tick, Grid grid)
    {
        var step = Lesson.TicksPerWhole / (int)grid;
        return (int)Math.Round(tick / step, MidpointRounding.AwayFromZero) * step;
    }

    /// <summary>Самая простая сетка, в которую удары ложатся точно, а если такой нет - ближайшая.</summary>
    private static Grid Fitting(TimeSignature time, ImmutableList<double> ticks)
    {
        var grids = GridsFor(time);
        var exact = grids.Where(grid => ticks.TrueForAll(tick => Off(tick, grid) <= Exact)).ToList();
        return exact.Count > 0 ? exact[0] : grids.MinBy(grid => ticks.Sum(tick => Off(tick, grid)));

        static double Off(double tick, Grid grid) => Math.Abs(tick - Nearest(tick, grid));
    }
}
