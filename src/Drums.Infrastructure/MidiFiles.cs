using System.Collections.Immutable;
using System.Text;
using Drums.App;
using Drums.Core;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Interaction;

namespace Drums.Infrastructure;

public sealed class MidiFiles : IMidiFiles
{
    public SongReading Read(string path)
    {
        try
        {
            var file = MidiFile.Read(path, new ReadingSettings { TextEncoding = Encoding.UTF8 });
            return file.TimeDivision is TicksPerQuarterNoteTimeDivision { TicksPerQuarterNote: > 0 and var perQuarter }
                ? new SongRead(Song(file, perQuarter, Path.GetFileNameWithoutExtension(path)))
                : new SongUnreadable("время в файле записано в кадрах видео, а не в долях");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or MidiException or ArgumentException or NotSupportedException)
        {
            return new SongUnreadable(error is FileNotFoundException or DirectoryNotFoundException ? "файл не найден" : error.Message);
        }
    }

    private static MidiSong Song(MidiFile file, int perQuarter, string title)
    {
        var map = file.GetTempoMap();
        var start = new MidiTimeSpan(0);
        return new MidiSong(
            title,
            [map.GetTempoAtTime(start).BeatsPerMinute, .. map.GetTempoChanges().Where(change => change.Time > 0).Select(change => change.Value.BeatsPerMinute)],
            [Time(map.GetTimeSignatureAtTime(start)), .. map.GetTimeSignatureChanges().Where(change => change.Time > 0).Select(change => Time(change.Value))],
            [.. file.GetTrackChunks().Index().SelectMany(track => Tracks(track.Item, track.Index + 1, perQuarter))]);
    }

    /// <summary>В одной дорожке бывают ноты разных каналов, например в файлах старого формата.</summary>
    private static IEnumerable<MidiTrack> Tracks(TrackChunk chunk, int number, int perQuarter)
    {
        var name = chunk.Events.OfType<SequenceTrackNameEvent>().FirstOrDefault()?.Text?.Trim('\0', ' ');
        return chunk.GetTimedEvents()
            .Select(timed => (timed.Time, On: timed.Event as NoteOnEvent))
            .Where(timed => timed.On is not null && timed.On.Velocity > 0)
            .GroupBy(timed => (int)timed.On!.Channel + 1)
            .Select(channel => new MidiTrack(
                string.IsNullOrEmpty(name) ? $"Дорожка {number}" : name,
                channel.Key,
                [.. channel.Select(timed => new CapturedNote((double)timed.Time * Lesson.TicksPerQuarter / perQuarter, timed.On!.NoteNumber, timed.On.Velocity))]));
    }

    private static Core.TimeSignature Time(Melanchall.DryWetMidi.Interaction.TimeSignature time) => new(time.Numerator, time.Denominator);
}
