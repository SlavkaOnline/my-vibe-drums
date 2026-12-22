using Drums.Core;

namespace Drums.UnitTests;

public sealed class EvennessTests
{
    [Fact]
    public void Steadily_late_playing_is_even() =>
        Assert.Equal(new Evenness(7, TimeSpan.Zero, TimeSpan.Zero), Play(40, 40, 40, 40, 40, 40, 40, 40));

    [Fact]
    public void Rushing_and_wobbling_are_told_apart()
    {
        // Каждая восьмая на 5 мс раньше, за такт из восьми выходит 40 мс.
        var rushing = Play(0, -5, -10, -15, -20, -25, -30, -35)!;
        Assert.Equal((5, -40), (Math.Round(rushing.MeanError.TotalMilliseconds), Math.Round(rushing.DriftPerBar.TotalMilliseconds)));

        var wobbling = Play(0, 20, 0, 20, 0, 20, 0, null)!;
        Assert.Equal((20, 0), (Math.Round(wobbling.MeanError.TotalMilliseconds), Math.Round(wobbling.DriftPerBar.TotalMilliseconds)));
    }

    [Fact]
    public void Gaps_across_a_missed_note_are_not_measured() => Assert.Null(Play(0, 0, null, 0, 0, null, 0, 0));

    private static Evenness? Play(params int?[] deltas)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse("title: Т\ntempo: 60\ntime: 4/4\ngrid: 8\n[1]\nSD | xxxx xxxx |", "t").Value).Lesson;
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), tick => lesson.TimeOf(0, tick, 60));
        foreach (var (index, delta) in deltas.Index())
        {
            if (delta is { } ms)
            {
                score = score.Strike(new PlayedHit(lesson.TimeOf(0, index * 6, 60) + TimeSpan.FromMilliseconds(ms), index * 6, new KnownPad(new Pad(Drum.Snare)), 100));
            }
        }

        return PracticeReport.Of(lesson.Time, [new PassResult(0, 60, true, false, score.Settle(TimeSpan.FromMinutes(1)))]).Evenness;
    }
}
