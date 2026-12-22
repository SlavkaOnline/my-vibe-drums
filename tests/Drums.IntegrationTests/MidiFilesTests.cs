using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;

namespace Drums.IntegrationTests;

public sealed class MidiFilesTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("drums-test-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void Drum_part_of_a_score_becomes_a_lesson()
    {
        // Как в файле нотного редактора: 480 делений на четверть, служебная дорожка и партии отдельно.
        var path = Write(
            new TrackChunk(new SequenceTrackNameEvent("Песня"), new TimeSignatureEvent(4, 4), new SetTempoEvent(600_000)),
            Track("Бас", 0, (0, 40), (480, 40)),
            Track("Ударные", 9, (0, 36), (0, 42), (240, 42), (480, 38), (480, 46), (960, 36), (1440, 38), (1920, 49)));

        var song = Assert.IsType<SongRead>(new MidiFiles().Read(path).Value).Song;
        var take = Assert.IsType<Take>(MidiImport.Read(song).Value);
        var (lesson, losses) = LessonDraft.Of(take).Build();

        Assert.Equal(["Ударные"], take.Parts.Select(part => part.Name));
        Assert.Equal(("score", 100, new Drums.Core.TimeSignature(4, 4)), (lesson.Title, lesson.Tempo, lesson.Time));
        Assert.Empty(losses);
        Assert.Contains("HH      | xx o- -- -- |", LessonFormat.Write(lesson));
        Assert.Contains("SD      | -- x- -- x- |", LessonFormat.Write(lesson));
        Assert.Contains("[2]", LessonFormat.Write(lesson));
    }

    [Fact]
    public void File_that_is_not_midi_gives_a_reason()
    {
        var path = Path.Combine(_home, "a.mid");
        File.WriteAllText(path, "это не MIDI");

        Assert.IsType<SongUnreadable>(new MidiFiles().Read(path).Value);
        Assert.IsType<SongUnreadable>(new MidiFiles().Read(Path.Combine(_home, "нет.mid")).Value);
    }

    [Theory]
    [InlineData(@"/a/my\ beat\(1\).mid ", "/a/my beat(1).mid")]
    [InlineData("'/a/my beat.mid'", "/a/my beat.mid")]
    [InlineData("/a/b.mid", "/a/b.mid")]
    public void Path_of_a_dropped_file_is_understood(string pasted, string path)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "В Windows обратная косая черта разделяет папки");
        Assert.Equal(path, Tui.PastedPath.Clean(pasted));
    }

    private string Write(params TrackChunk[] tracks)
    {
        var path = Path.Combine(_home, "score.mid");
        SampleMidi.Write(path, tracks);
        return path;
    }

    private static TrackChunk Track(string name, int channel, params (int Time, int Note)[] notes) => SampleMidi.Track(name, channel, notes);
}

/// <summary>Собирает .mid так, как это делают нотные редакторы.</summary>
internal static class SampleMidi
{
    public const int PerQuarter = 480;

    public static void Write(string path, params TrackChunk[] tracks) =>
        new MidiFile(tracks) { TimeDivision = new TicksPerQuarterNoteTimeDivision(PerQuarter) }
            .Write(path, settings: new WritingSettings { TextEncoding = System.Text.Encoding.UTF8 });

    public static TrackChunk Track(string name, int channel, params (int Time, int Note)[] notes)
    {
        var events = notes
            .SelectMany(note => ((int Time, int Order, int Note)[])[(note.Time, 1, note.Note), (note.Time + 60, 0, note.Note)])
            .OrderBy(note => note.Time).ThenBy(note => note.Order);
        var track = new TrackChunk(new SequenceTrackNameEvent(name));
        var last = 0;
        foreach (var (time, isOn, note) in events)
        {
            track.Events.Add(isOn == 1
                ? new NoteOnEvent((SevenBitNumber)note, (SevenBitNumber)80) { Channel = (FourBitNumber)channel, DeltaTime = time - last }
                : new NoteOffEvent((SevenBitNumber)note, (SevenBitNumber)0) { Channel = (FourBitNumber)channel, DeltaTime = time - last });
            last = time;
        }

        return track;
    }
}
