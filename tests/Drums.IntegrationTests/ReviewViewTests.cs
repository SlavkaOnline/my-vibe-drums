using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.Tui;

namespace Drums.IntegrationTests;

public sealed class ReviewViewTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("drums-test-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Everything_fits_the_narrowest_window(bool isRecorded)
    {
        // Много незнакомых нот: список потерь длиннее обычного.
        var desk = Desk(isRecorded, [.. Enumerable.Range(60, 12).Select(note => new CapturedNote(note - 60, note, 90)), new(12, 38, 80)]);
        foreach (var _ in Enumerable.Range(0, 2))
        {
            foreach (var row in desk.State.Rows)
            {
                Assert.Matches("Esc - (заново|выйти)$", Frame(desk).Split('\n')[^1]);
                desk.Press(ReviewKey.Down);
            }

            desk.Press(ReviewKey.Switch);
        }
    }

    [Fact]
    public void List_names_every_loss()
    {
        var desk = Desk(isRecorded: false, [.. Enumerable.Range(60, 12).Select(note => new CapturedNote(note - 60, note, 90)), new(12, 38, 80)]);

        var frame = Frame(desk).ReplaceLineEndings(" ");
        Assert.All(Enumerable.Range(60, 12), note => Assert.Contains($"нота {note},", frame));
        Assert.Contains("сила", frame);
    }

    [Fact]
    public void Another_grid_changes_the_notes_on_the_screen()
    {
        var desk = Desk(isRecorded: true, [new(0, 38, 90), new(2, 38, 90)]);
        Assert.Contains("слилось ударов: 1", Frame(desk));

        desk.Press(ReviewKey.Down);
        desk.Press(ReviewKey.More);
        desk.Press(ReviewKey.More);

        Assert.Contains("Сетка: шестнадцатые", Frame(desk));
        Assert.DoesNotContain("слилось", Frame(desk));
    }

    private ReviewDesk Desk(bool isRecorded, ImmutableList<CapturedNote> notes) => new(
        new FileLessonLibrary(_home),
        new Take("Т", 60, new(4, 4), [new CapturedPart("Ударные", notes)], DrumKit.Empty.Assign(new(Drum.Snare), [38]), isRecorded ? 1 : null, []));

    private static string Frame(ReviewDesk desk) => new ReviewView(ScoreGlyphs.Unicode).Render(desk.State, 80, 23).ToString();
}
