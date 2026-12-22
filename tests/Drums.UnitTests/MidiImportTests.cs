using Drums.Core;

namespace Drums.UnitTests;

public sealed class MidiImportTests
{
    [Fact]
    public void Only_the_drum_channel_is_offered_when_there_is_one()
    {
        var take = Take(new MidiSong("Т", [100], [new(4, 4)], [Track("Бас", 1), Track("Барабаны", 10), Track("Перкуссия", 10)]));

        Assert.Equal(["Барабаны", "Перкуссия"], take.Parts.Select(part => part.Name));
        Assert.Equal(["Бас"], Take(new MidiSong("Т", [100], [new(4, 4)], [Track("Бас", 1)])).Parts.Select(part => part.Name));
    }

    [Fact]
    public void First_tempo_and_time_are_used_and_changes_are_reported()
    {
        var take = Take(new MidiSong("Т", [300.4, 90], [new(2, 2), new(3, 4)], [Track("Б", 10)]));

        Assert.Equal((240, new TimeSignature(4, 4)), (take.Tempo, take.Time));
        Assert.Equal([new TempoChanges(), new TempoLimited(300.4, 240), new TimeChanges(new(4, 4))], take.Losses.Select(loss => loss.Value));
    }

    [Theory]
    [InlineData(7, 16)]
    [InlineData(17, 4)]
    public void Unsupported_time_is_refused(int beats, int unit) =>
        Assert.IsType<ImportRefused>(MidiImport.Read(new MidiSong("Т", [100], [new(beats, unit)], [Track("Б", 10)])).Value);

    [Fact]
    public void File_without_notes_is_refused() =>
        Assert.IsType<ImportRefused>(MidiImport.Read(new MidiSong("Т", [100], [new(4, 4)], [])).Value);

    private static Take Take(MidiSong song) => Assert.IsType<Take>(MidiImport.Read(song).Value);

    private static MidiTrack Track(string name, int channel) => new(name, channel, [new CapturedNote(0, 38, 80)]);
}
