using Drums.Core;

namespace Drums.UnitTests;

public sealed class PracticeReportTests
{
    [Fact]
    public void Mistakes_are_split_by_kind_bar_and_drum()
    {
        // Первый такт чистый, во втором пропуск, не тот барабан и лишний удар.
        var report = Play("[1-2]\nSD | x--- x--- x--- x--- |", [(0, Drum.Snare), (12, Drum.Snare), (24, Drum.Snare), (36, Drum.Snare), (48, Drum.Snare), (60, Drum.Crash), (66, Drum.Kick), (84, Drum.Snare)]);

        Assert.Equal(new MistakeCounts(Missed: 1, WrongDrum: 1, WrongZone: 0, WrongOpening: 0, Extras: 1), report.Mistakes);
        Assert.Equal([(0, new PlaceReport(4, 4, 0)), (1, new PlaceReport(4, 2, 1))], report.Bars.Select(bar => (bar.Key, bar.Value)));
        Assert.Equal([(Drum.Kick, new PlaceReport(0, 0, 1)), (Drum.Snare, new PlaceReport(8, 6, 0))], report.Drums.Select(drum => (drum.Key, drum.Value)));
        Assert.Equal(1, report.WorstBar);
    }

    [Theory]
    [InlineData("[1-2]\nSD | x--- x--- x--- x--- |", new[] { 0, 12, 24, 36, 48, 60, 72 })]
    [InlineData("[1]\nSD | x--- x--- x--- x--- |", new[] { 0 })]
    public void One_mistake_or_one_bar_gives_no_advice(string bars, int[] played) =>
        Assert.Null(Play(bars, [.. played.Select(tick => (tick, Drum.Snare))]).WorstBar);

    [Fact]
    public void Lesson_version_depends_only_on_notes()
    {
        const string notes = "\n[1]\nSD | x--- x--- x--- x--- |";
        var hash = Parse("title: А\ntempo: 60\ntime: 4/4" + notes).ContentHash();

        Assert.Equal(hash, Parse("title: Б\ntempo: 90\ntime: 4/4" + notes).ContentHash());
        Assert.NotEqual(hash, Parse("title: А\ntempo: 60\ntime: 4/4" + notes.Replace("SD", "FT")).ContentHash());
        Assert.NotEqual(hash, Parse("title: А\ntempo: 60\ntime: 4/4" + notes.Replace("x--- |", "---- |")).ContentHash());
    }

    private static PracticeReport Play(string bars, (int Tick, Drum Drum)[] hits)
    {
        var lesson = Parse($"title: Т\ntempo: 60\ntime: 4/4\n{bars}");
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), tick => lesson.TimeOf(0, tick, 60));
        foreach (var (tick, drum) in hits)
        {
            score = score.Strike(new PlayedHit(lesson.TimeOf(0, tick, 60), tick, new KnownPad(new Pad(drum)), 100));
        }

        return PracticeReport.Of(lesson.Time, [new PassResult(0, 60, true, false, score.Settle(TimeSpan.FromMinutes(1)))]);
    }

    private static Lesson Parse(string text) => Assert.IsType<ParsedLesson>(LessonFormat.Parse(text, "t").Value).Lesson;
}
