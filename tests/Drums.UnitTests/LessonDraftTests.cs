using System.Collections.Immutable;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class LessonDraftTests
{
    private static readonly DrumKit Kit = DrumKit.Empty
        .Assign(new(Drum.Kick), [36]).Assign(new(Drum.Snare), [38]).Assign(new(Drum.Snare, Zone.Rim), [40])
        .Assign(new(Drum.HiHat, Zone.Main, Opening.Closed), [42]).Assign(new(Drum.HiHat, Zone.Main, Opening.Open), [46]);

    [Fact]
    public void Uneven_hits_are_put_on_the_grid_and_the_grid_can_be_changed_later()
    {
        // Вторая нота сыграна между восьмыми, на третьей из шестнадцатых.
        var draft = Record(bars: 1, (-1.2, 36), (3.4, 38), (11, 38), (25, 36));

        Assert.Equal([0, 3, 12, 24], Ticks(draft with { Grid = Grid.Sixteenths }));
        Assert.Equal([0, 6, 12, 24], Ticks(draft with { Grid = Grid.Eighths }));
        Assert.Equal([0, 4, 12, 24], Ticks(draft with { Grid = Grid.EighthTriplets }));
    }

    [Fact]
    public void Hits_that_do_not_fit_are_reported()
    {
        var (lesson, losses) = Record(bars: 1, (0, 38), (1, 38), (12, 99), (47, 36)).Build();

        Assert.Single(lesson.Bars);
        Assert.Single(lesson.Bars[0].Notes);
        Assert.Equal([new SkippedNote(99, 1), new MergedHits(1), new HitsAfterEnd(1)], losses.Select(loss => loss.Value));
    }

    [Fact]
    public void Zones_are_kept_only_when_asked()
    {
        var draft = Record(bars: 1, (0, 40), (12, 46));

        Assert.Equal([Zone.Main, Zone.Main], Notes(draft).Select(note => note.Pad.Zone));
        Assert.Equal([(Zone.Rim, true), (Zone.Main, false)], Notes(draft with { KeepsZones = true }).Select(note => (note.Pad.Zone, note.ZoneRequired)));
        Assert.Equal(Opening.Open, Notes(draft)[1].Pad.Opening);
    }

    [Fact]
    public void Imported_bars_choose_their_own_grid()
    {
        var take = Import((0, 38), (12, 38), (48, 38), (52, 38), (56, 38), (96, 38), (99, 38));

        Assert.Equal([Grid.Eighths, Grid.EighthTriplets, Grid.Sixteenths], LessonDraft.Of(take).Build().Lesson.Bars.Select(bar => bar.Grid));
    }

    [Fact]
    public void Saved_text_reads_back_as_the_same_lesson()
    {
        var lesson = LessonDraft.Of(Import((0, 46), (0, 36), (0, 40), (52, 38), (99, 42))).Build().Lesson;

        var read = Assert.IsType<ParsedLesson>(LessonFormat.Parse(LessonFormat.Write(lesson), "x").Value).Lesson;
        Assert.Equal(lesson.ContentHash(), read.ContentHash());
        Assert.Equal((lesson.Id, lesson.Title), (read.Id, read.Title));
    }

    [Theory]
    [InlineData("Мой бит №2!", "мой-бит-2")]
    [InlineData("../../x", "x")]
    [InlineData("???", "lesson")]
    public void Title_gives_a_safe_file_name(string title, string id) => Assert.Equal(id, LessonDraft.IdOf(title));

    private static LessonDraft Record(int bars, params (double Tick, int Note)[] hits) =>
        LessonDraft.Of(new Take("Т", 60, new(4, 4), [Part(hits)], Kit, bars, []));

    private static Take Import(params (double Tick, int Note)[] hits) => new("Т", 60, new(4, 4), [Part(hits)], Kit, null, []);

    private static CapturedPart Part((double Tick, int Note)[] hits) => new("", [.. hits.Select(hit => new CapturedNote(hit.Tick, hit.Note, 100))]);

    private static ImmutableList<LessonNote> Notes(LessonDraft draft) => [.. draft.Build().Lesson.Bars.SelectMany(bar => bar.Notes)];

    private static IEnumerable<int> Ticks(LessonDraft draft) => Notes(draft).Select(note => note.Tick);
}
