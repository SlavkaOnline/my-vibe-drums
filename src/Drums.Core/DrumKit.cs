using System.Collections.Immutable;

namespace Drums.Core;

public enum Drum { Kick, Snare, Tom1, Tom2, FloorTom, HiHat, HiHatPedal, Crash, Ride, Crash2 }

public enum Zone { Main, Rim, Edge }

/// <summary>Открытие хай-хэта. <see cref="None"/> - не относится к барабану или неизвестно.</summary>
public enum Opening { None, Closed, Open }

public sealed record Pad(Drum Drum, Zone Zone = Zone.Main, Opening Opening = Opening.None);

public sealed record KnownPad(Pad Pad);

public sealed record UnknownNote(int Note);

public union Recognition(KnownPad, UnknownNote);

/// <summary>Раскладка установки: каждая MIDI-нота относится не более чем к одной зоне.</summary>
public sealed record DrumKit(ImmutableSortedDictionary<int, Pad> Pads)
{
    public static DrumKit Empty { get; } = new(ImmutableSortedDictionary<int, Pad>.Empty);

    public bool IsEmpty => Pads.IsEmpty;

    public Recognition Recognize(int note) => Pads.TryGetValue(note, out var pad) ? new KnownPad(pad) : new UnknownNote(note);

    /// <summary>Раскладка для урока. Если второго крэша в нотах нет, ноту крэша можно сыграть на любом из двух.</summary>
    public DrumKit For(Lesson lesson) => lesson.Bars.Any(bar => bar.Notes.Any(note => note.Pad.Drum is Drum.Crash2))
        ? this
        : this with
        {
            Pads = Pads.ToImmutableSortedDictionary(
                entry => entry.Key,
                entry => entry.Value.Drum is Drum.Crash2 ? entry.Value with { Drum = Drum.Crash } : entry.Value),
        };

    public ImmutableList<int> NotesOf(Pad pad) =>
        [.. Pads.Where(entry => Covers(entry.Value, pad)).Select(entry => entry.Key)];

    /// <summary>Чужая зона, за которой уже закреплена нота.</summary>
    public Pad? OwnerOtherThan(Pad pad, int note) =>
        Pads.TryGetValue(note, out var owner) && !IsSameZone(owner, pad) ? owner : null;

    /// <summary>Назначает зоне ноты вместо прежних. Ноты, занятые другой зоной, переходят к новой.</summary>
    public DrumKit Assign(Pad pad, IEnumerable<int> notes)
    {
        var pads = Clear(pad).Pads;
        foreach (var note in notes)
        {
            // Одна нота на закрытый и открытый хай-хэт: открытие останется неизвестным и не оценивается.
            var shared = pads.TryGetValue(note, out var owner) && IsSameZone(owner, pad) && owner != pad;
            pads = pads.SetItem(note, shared ? pad with { Opening = Opening.None } : pad);
        }

        return this with { Pads = pads };
    }

    public DrumKit Clear(Pad pad)
    {
        var pads = Pads;
        foreach (var note in NotesOf(pad))
        {
            pads = Pads[note] == pad
                ? pads.Remove(note)
                : pads.SetItem(note, pad with { Opening = pad.Opening is Opening.Closed ? Opening.Open : Opening.Closed });
        }

        return this with { Pads = pads };
    }

    private static bool Covers(Pad assigned, Pad pad) =>
        assigned == pad || (assigned.Opening is Opening.None && IsSameZone(assigned, pad));

    private static bool IsSameZone(Pad a, Pad b) => a.Drum == b.Drum && a.Zone == b.Zone;
}
