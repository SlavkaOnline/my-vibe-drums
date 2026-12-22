using System.Collections.Immutable;

namespace Drums.Core;

public enum Stroke { Normal, Accent, Ghost }

/// <summary>Сетка такта: на сколько долей делится целая нота.</summary>
public enum Grid { Eighths = 8, EighthTriplets = 12, Sixteenths = 16, SixteenthTriplets = 24 }

public sealed record TimeSignature(int Beats, int Unit)
{
    public int BarTicks => Beats * Lesson.TicksPerWhole / Unit;
}

/// <param name="Tick">Место в такте, <see cref="Lesson.TicksPerQuarter"/> на четверть.</param>
/// <param name="ZoneRequired">Удар в другую зону того же барабана будет ошибкой.</param>
public sealed record LessonNote(int Tick, Pad Pad, Stroke Stroke, bool ZoneRequired);

/// <summary>Ноты упорядочены по времени, одновременные - по барабану.</summary>
public sealed record Bar(Grid Grid, ImmutableList<LessonNote> Notes)
{
    public bool SameAs(Bar other) => Grid == other.Grid && Notes.SequenceEqual(other.Notes);
}

public sealed record Own;

public sealed record Starter;

/// <summary>Упражнение, созданное по ошибкам в другом уроке.</summary>
public sealed record Generated(string Source, string SourceBars, string Reason, int TargetTempo);

public union LessonOrigin(Own, Starter, Generated);

/// <param name="Tempo">Четвертей в минуту при любом размере.</param>
public sealed record Lesson(
    string Id,
    string Title,
    int Tempo,
    TimeSignature Time,
    bool StrictZones,
    LessonOrigin Origin,
    ImmutableList<Bar> Bars)
{
    public const int MinTempo = 30;
    public const int MaxTempo = 240;

    // Наименьшая сетка, в которой и шестнадцатые, и их триоли занимают целое число делений.
    public const int TicksPerWhole = 48;
    public const int TicksPerQuarter = TicksPerWhole / 4;

    /// <summary>Темп в процентах от темпа урока, в допустимых пределах.</summary>
    public int TempoAt(int percent) =>
        Math.Clamp((int)Math.Round(Tempo * percent / 100.0, MidpointRounding.AwayFromZero), MinTempo, MaxTempo);

    /// <summary>Время от начала урока. Считается от начала, а не суммой интервалов, поэтому ошибка не копится.</summary>
    /// <param name="bar">Номер такта с нуля.</param>
    public TimeSpan TimeOf(int bar, int tick, double tempo) =>
        TimeSpan.FromMinutes(((bar * Time.BarTicks) + tick) / (TicksPerQuarter * tempo));
}
