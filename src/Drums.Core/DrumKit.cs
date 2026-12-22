using System.Collections.Immutable;

namespace Drums.Core;

public enum Drum { Kick, Snare, Tom1, Tom2, FloorTom, HiHat, HiHatPedal, Crash, Ride }

public enum Zone { Main, Rim, Edge, Bell }

/// <summary>Открытие хай-хэта. <see cref="None"/> - не относится к барабану или неизвестно.</summary>
public enum Opening { None, Closed, Open }

public sealed record Pad(Drum Drum, Zone Zone = Zone.Main, Opening Opening = Opening.None);

/// <summary>Крайние положения педали. У разных модулей закрытому может отвечать и большее, и меньшее значение.</summary>
/// <param name="Threshold">Доля хода от закрытого положения, с которой хай-хэт считается открытым.</param>
public sealed record PedalRange(int Controller, int Closed, int Open, double Threshold = 0.5)
{
    public Opening At(int value) =>
        (double)(value - Closed) / (Open - Closed) >= Threshold ? Opening.Open : Opening.Closed;
}

public sealed record KnownPad(Pad Pad);

public sealed record UnknownNote(int Note);

public union Recognition(KnownPad, UnknownNote);

/// <summary>Раскладка установки: каждая MIDI-нота относится не более чем к одной зоне.</summary>
public sealed record DrumKit(ImmutableSortedDictionary<int, Pad> Pads, PedalRange? Pedal)
{
    public static DrumKit Empty { get; } = new(ImmutableSortedDictionary<int, Pad>.Empty, null);

    public bool IsEmpty => Pads.IsEmpty;

    /// <param name="pedalValue">Последнее известное положение педали.</param>
    public Recognition Recognize(int note, int? pedalValue)
    {
        if (!Pads.TryGetValue(note, out var pad))
        {
            return new UnknownNote(note);
        }

        return pad is { Drum: Drum.HiHat, Opening: Opening.None } && Pedal is { } pedal && pedalValue is { } value
            ? new KnownPad(pad with { Opening = pedal.At(value) })
            : new KnownPad(pad);
    }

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
            // Одна нота на закрытый и открытый хай-хэт: открытие определит педаль.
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
