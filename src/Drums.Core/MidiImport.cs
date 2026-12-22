using System.Collections.Immutable;

namespace Drums.Core;

/// <param name="Channel">С единицы. Ударные обычно на десятом.</param>
public sealed record MidiTrack(string Name, int Channel, ImmutableList<CapturedNote> Notes);

/// <summary>Содержимое MIDI-файла, нужное для урока.</summary>
/// <param name="Tempos">Начальный темп и все смены.</param>
/// <param name="Times">Начальный размер и все смены.</param>
public sealed record MidiSong(string Title, ImmutableList<double> Tempos, ImmutableList<TimeSignature> Times, ImmutableList<MidiTrack> Tracks);

public sealed record ImportRefused(string Reason);

public union MidiImportResult(Take, ImportRefused);

/// <summary>Превращает MIDI-файл в материал для урока.</summary>
public static class MidiImport
{
    private const int DrumChannel = 10;

    /// <summary>Раскладка General MIDI. Колокольчики, тарелки splash и china и прочая перкуссия не назначены.</summary>
    public static DrumKit GeneralMidi { get; } = DrumKit.Empty
        .Assign(new(Drum.Kick), [35, 36])
        .Assign(new(Drum.Snare), [38, 40])
        .Assign(new(Drum.Snare, Zone.Rim), [37])
        .Assign(new(Drum.FloorTom), [41, 43])
        .Assign(new(Drum.Tom2), [45, 47])
        .Assign(new(Drum.Tom1), [48, 50])
        .Assign(new(Drum.HiHat, Zone.Main, Opening.Closed), [42])
        .Assign(new(Drum.HiHat, Zone.Main, Opening.Open), [46])
        .Assign(new(Drum.HiHatPedal), [44])
        .Assign(new(Drum.Crash), [49])
        .Assign(new(Drum.Crash2), [57])
        .Assign(new(Drum.Ride), [51, 53, 59]);

    public static MidiImportResult Read(MidiSong song)
    {
        var played = song.Tracks.RemoveAll(track => track.Notes.IsEmpty);
        var drums = played.FindAll(track => track.Channel == DrumChannel);
        if (played.IsEmpty)
        {
            return new ImportRefused("в файле нет нот");
        }

        if (Supported(song.Times[0]) is not { } time)
        {
            return new ImportRefused($"размер {song.Times[0].Beats}/{song.Times[0].Unit} не поддерживается");
        }

        var losses = ImmutableList.CreateBuilder<DraftLoss>();
        if (song.Tempos.Count > 1)
        {
            losses.Add(new TempoChanges());
        }

        var tempo = (int)Math.Clamp(Math.Round(song.Tempos[0]), Lesson.MinTempo, Lesson.MaxTempo);
        if (Math.Abs(tempo - song.Tempos[0]) > 0.5)
        {
            losses.Add(new TempoLimited(song.Tempos[0], tempo));
        }

        if (song.Times.Count > 1)
        {
            losses.Add(new TimeChanges(time));
        }

        return new Take(
            song.Title, tempo, time, [.. (drums.IsEmpty ? played : drums).Select(track => new CapturedPart(track.Name, track.Notes))],
            GeneralMidi, Bars: null, losses.ToImmutable());
    }

    /// <summary>Тот же по длине размер со знаменателем 4 или 8.</summary>
    private static TimeSignature? Supported(TimeSignature time)
    {
        var same = time.Unit switch
        {
            < 4 => new TimeSignature(time.Beats * 4 / time.Unit, 4),
            > 8 when time.Beats * 8 % time.Unit == 0 => new TimeSignature(time.Beats * 8 / time.Unit, 8),
            _ => time,
        };
        return same is { Unit: 4 or 8, Beats: >= 1 and <= 16 } ? same : null;
    }
}
