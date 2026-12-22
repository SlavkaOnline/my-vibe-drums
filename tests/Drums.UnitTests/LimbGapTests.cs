using Drums.Core;

namespace Drums.UnitTests;

public sealed class LimbGapTests
{
    [Fact]
    public void Late_foot_is_measured_against_the_hand_and_not_the_click()
    {
        var gaps = Play("SD | x--- x--- |\nBD | x--- x--- |", (0, Drum.Snare, 40), (0, Drum.Kick, 60), (12, Drum.Snare, -30), (12, Drum.Kick, 20));

        Assert.Equal([new LimbGap(Drum.Kick, Drum.Snare, Total: 2, Together: 1, TimeSpan.FromMilliseconds(35))], gaps);
    }

    [Fact]
    public void Each_hand_is_paired_with_the_foot_and_the_worst_pair_comes_first()
    {
        var gaps = Play("HH | x--- ---- |\nSD | x--- ---- |\nBD | x--- ---- |", (0, Drum.HiHat, 0), (0, Drum.Kick, -10), (0, Drum.Snare, 45));

        Assert.Equal(
            [
                new LimbGap(Drum.Kick, Drum.Snare, 1, 0, TimeSpan.FromMilliseconds(-55)),
                new LimbGap(Drum.Kick, Drum.HiHat, 1, 1, TimeSpan.FromMilliseconds(-10)),
            ],
            gaps);
    }

    [Fact]
    public void Missed_and_separate_notes_are_not_compared() =>
        Assert.Empty(Play("SD | x--- x--- |\nBD | x--- --x- |", (0, Drum.Snare, 0), (12, Drum.Snare, 0), (18, Drum.Kick, 0)));

    private static IReadOnlyList<LimbGap> Play(string bar, params (int Tick, Drum Drum, int Ms)[] hits)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 2/4\n[1]\n{bar}", "t").Value).Lesson;
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), tick => lesson.TimeOf(0, tick, 60));
        foreach (var (tick, drum, ms) in hits)
        {
            score = score.Strike(new PlayedHit(lesson.TimeOf(0, tick, 60) + TimeSpan.FromMilliseconds(ms), tick, new KnownPad(new Pad(drum)), 100));
        }

        return PracticeReport.Of(lesson.Time, [new PassResult(0, 60, true, false, score.Settle(TimeSpan.FromMinutes(1)))]).Limbs;
    }
}
