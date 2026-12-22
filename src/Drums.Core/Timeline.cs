using System.Collections.Immutable;

namespace Drums.Core;

/// <summary>С момента <paramref name="At"/> и места <paramref name="Tick"/> действует новый темп.</summary>
public sealed record TempoSegment(TimeSpan At, double Tick, double Tempo)
{
    public TimeSpan TimeOf(double tick) => At + TimeSpan.FromMinutes((tick - Tick) / (Lesson.TicksPerQuarter * Tempo));

    public double TickAt(TimeSpan time) => Tick + ((time - At).TotalMinutes * Lesson.TicksPerQuarter * Tempo);
}

/// <summary>Связь музыкального места и времени. Считается от начала отрезка темпа, поэтому ошибка не копится.</summary>
public sealed record Timeline(ImmutableList<TempoSegment> Segments)
{
    public static Timeline Start(TimeSpan at, double tick, double tempo) => new([new TempoSegment(at, tick, tempo)]);

    public TimeSpan TimeOf(double tick) =>
        (Segments.FindLast(segment => segment.Tick <= tick) ?? Segments[0]).TimeOf(tick);

    public double TickAt(TimeSpan time) =>
        (Segments.FindLast(segment => segment.At <= time) ?? Segments[0]).TickAt(time);

    public double TempoAt(double tick) => (Segments.FindLast(segment => segment.Tick <= tick) ?? Segments[0]).Tempo;

    /// <summary>Меняет темп с заданного места. Всё, что раньше него, остаётся на своих местах.</summary>
    public Timeline ChangeTempo(double fromTick, double tempo) =>
        new(Segments.RemoveAll(segment => segment.Tick >= fromTick).Add(new TempoSegment(TimeOf(fromTick), fromTick, tempo)));
}
