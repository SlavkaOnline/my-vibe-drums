using System.Collections.Immutable;

namespace Drums.Core;

public enum Timing { Early, Perfect, Late }

/// <summary>Нота ещё не сыграна, и её время не вышло.</summary>
public sealed record Pending;

/// <param name="Delta">Минус - рано, плюс - поздно.</param>
/// <param name="OtherZone">Сыграна другая зона, но урок её не требует.</param>
public sealed record NoteHit(Timing Timing, TimeSpan Delta, int Velocity, bool OtherZone);

public sealed record WrongZone(TimeSpan Delta, Pad Played);

public sealed record WrongOpening(TimeSpan Delta, Pad Played);

public sealed record WrongDrum(TimeSpan Delta, Recognition Played);

public sealed record Missed;

public union NoteResult(Pending, NoteHit, WrongZone, WrongOpening, WrongDrum, Missed);

/// <param name="Tick">Место от начала урока.</param>
/// <param name="At">Когда нота должна прозвучать.</param>
public sealed record ScoredNote(int Tick, LessonNote Note, TimeSpan At, NoteResult Result);

/// <summary>Удар с уже учтённой поправкой на задержку.</summary>
public sealed record PlayedHit(TimeSpan At, double Tick, Recognition Pad, int Velocity);

/// <summary>Сопоставляет удары с нотами. Результат зависит только от нот и ударов, но не от того, когда их обработали.</summary>
/// <param name="Notes">По времени.</param>
/// <param name="Extras">Удары, которым не нашлось ноты.</param>
public sealed record Score(HitWindows Windows, ImmutableList<ScoredNote> Notes, ImmutableList<PlayedHit> Extras)
{
    public static Score Start(Lesson lesson, HitWindows windows, Func<int, TimeSpan> timeOf) => new(
        windows,
        [
            .. lesson.Bars.SelectMany((bar, index) => bar.Notes.Select(note => (Tick: (index * lesson.Time.BarTicks) + note.Tick, Note: note)))
                .Select(note => new ScoredNote(note.Tick, note.Note, timeOf(note.Tick), new Pending())),
        ],
        []);

    /// <summary>Есть ли рядом нота, которая ещё ждёт удара.</summary>
    public bool Expects(TimeSpan at) => Notes.Exists(note => note.Result is Pending && Within(note.At, at));

    public Score Strike(PlayedHit hit)
    {
        if (hit.Pad is not KnownPad { Pad: var pad })
        {
            return AddExtra(hit);
        }

        // Ближайшая нота, даже сыгранная: граница между соседними нотами проходит посередине.
        var nearest = Notes
            .Index()
            .Where(note => note.Item.Note.Pad.Drum == pad.Drum && Within(note.Item.At, hit.At))
            .OrderBy(note => (hit.At - note.Item.At).Duration())
            .ThenBy(note => note.Item.Result is Pending ? 0 : 1)
            .ThenBy(note => note.Item.Note.Pad.Zone == pad.Zone ? 0 : 1)
            .Take(1)
            .ToList();

        if (nearest is [var (index, note)] && note.Result is Pending)
        {
            return this with { Notes = Notes.SetItem(index, note with { Result = Judge(note, hit, pad) }) };
        }

        // Закрывая хай-хэт, ногой неизбежно играют и его педаль.
        return pad.Drum is Drum.HiHatPedal ? this : AddExtra(hit);
    }

    /// <summary>Закрывает ноты, время которых вышло к <paramref name="now"/>.</summary>
    public Score Settle(TimeSpan now)
    {
        var next = this;
        foreach (var (index, note) in Notes.Index())
        {
            if (note.At + Windows.Good >= now)
            {
                break;
            }

            if (note.Result is Pending)
            {
                next = next.Close(index, note);
            }
        }

        return next;
    }

    /// <summary>Забывает результаты с указанного места и назначает нотам новое время.</summary>
    public Score Replay(int fromTick, Func<int, TimeSpan> timeOf) => this with
    {
        Notes = [.. Notes.Select(note => note.Tick < fromTick ? note : note with { At = timeOf(note.Tick), Result = new Pending() })],
        Extras = Extras.RemoveAll(extra => extra.Tick >= fromTick),
    };

    /// <summary>Назначает новое время ещё не сыгранным нотам.</summary>
    public Score Retime(Func<int, TimeSpan> timeOf) => this with
    {
        Notes = [.. Notes.Select(note => note.Result is Pending ? note with { At = timeOf(note.Tick) } : note)],
    };

    private Score AddExtra(PlayedHit hit) => this with { Extras = Extras.Add(hit) };

    private NoteResult Judge(ScoredNote expected, PlayedHit hit, Pad played)
    {
        var delta = hit.At - expected.At;
        var pad = expected.Note.Pad;
        var otherZone = pad.Zone != played.Zone;
        if (otherZone && expected.Note.ZoneRequired)
        {
            return new WrongZone(delta, played);
        }

        // Если модуль не различает открытый и закрытый хай-хэт, открытие не оценивается.
        if (pad.Opening is not Opening.None && played.Opening is not Opening.None && pad.Opening != played.Opening)
        {
            return new WrongOpening(delta, played);
        }

        var timing = delta.Duration() <= Windows.Perfect ? Timing.Perfect : delta < TimeSpan.Zero ? Timing.Early : Timing.Late;
        return new NoteHit(timing, delta, hit.Velocity, otherZone);
    }

    private Score Close(int index, ScoredNote note)
    {
        var instead = Extras
            .Where(extra => Within(note.At, extra.At) && !IsSameDrum(extra, note))
            .MinBy(extra => (extra.At - note.At).Duration());
        return instead is null
            ? this with { Notes = Notes.SetItem(index, note with { Result = new Missed() }) }
            : this with
            {
                Notes = Notes.SetItem(index, note with { Result = new WrongDrum(instead.At - note.At, instead.Pad) }),
                Extras = Extras.Remove(instead),
            };
    }

    private static bool IsSameDrum(PlayedHit hit, ScoredNote note) => hit.Pad is KnownPad known && known.Pad.Drum == note.Note.Pad.Drum;

    private bool Within(TimeSpan expected, TimeSpan played) => (played - expected).Duration() <= Windows.Good;
}
