using Drums.Core;

namespace Drums.UnitTests;

public sealed class ScoreTests
{
    // 60 четвертей в минуту: такт 4 секунды, шестнадцатая 250 мс.
    private const string Snares = "SD | x--- x--- x--- x--- |";

    [Theory]
    [InlineData(HitLevel.FirstSteps, 50, Timing.Perfect)]
    [InlineData(HitLevel.FirstSteps, -150, Timing.Early)]
    [InlineData(HitLevel.Beginner, 20, Timing.Perfect)]
    [InlineData(HitLevel.Beginner, 60, Timing.Late)]
    [InlineData(HitLevel.Beginner, -40, Timing.Early)]
    [InlineData(HitLevel.Medium, 30, Timing.Late)]
    [InlineData(HitLevel.Strict, -16, Timing.Early)]
    public void Hit_is_judged_by_the_level_windows(HitLevel level, int delta, Timing expected)
    {
        var score = Strike(Lesson(Snares, level), 1000 + delta, Drum.Snare);

        Assert.Equal(new NoteHit(expected, TimeSpan.FromMilliseconds(delta), 100, false), score.Notes[1].Result.Value);
    }

    [Fact]
    public void Hit_outside_the_window_is_a_miss_and_an_extra()
    {
        var score = End(Strike(Lesson(Snares), 1120, Drum.Snare));

        Assert.IsType<Missed>(score.Notes[1].Result.Value);
        Assert.Single(score.Extras);
    }

    [Fact]
    public void Second_hit_on_the_same_note_is_extra()
    {
        var score = Strike(Strike(Lesson(Snares), 990, Drum.Snare), 1060, Drum.Snare);

        Assert.Equal(TimeSpan.FromMilliseconds(-10), Assert.IsType<NoteHit>(score.Notes[1].Result.Value).Delta);
        Assert.Single(score.Extras);
    }

    [Fact]
    public void Boundary_between_fast_notes_is_halfway()
    {
        // Шестнадцатые при 240: 62,5 мс между нотами, окно ±80.
        var lesson = Lesson("SD | xx-- ---- ---- ---- |", tempo: 240);

        Assert.IsType<NoteHit>(Strike(lesson, 30, Drum.Snare).Notes[0].Result.Value);
        Assert.IsType<NoteHit>(Strike(lesson, 33, Drum.Snare).Notes[1].Result.Value);
    }

    [Fact]
    public void Wrong_tom_is_a_single_mistake()
    {
        var struck = Strike(Lesson("FT | ---- x--- ---- ---- |"), 1010, Drum.Tom2);
        Assert.Single(struck.Extras);

        var score = End(struck);

        Assert.Equal(
            new WrongDrum(TimeSpan.FromMilliseconds(10), new KnownPad(new Pad(Drum.Tom2))),
            score.Notes[0].Result.Value);
        Assert.Empty(score.Extras);
    }

    [Fact]
    public void Other_zone_is_marked_but_a_required_one_is_a_mistake()
    {
        var rim = new Pad(Drum.Snare, Zone.Rim);

        Assert.True(Assert.IsType<NoteHit>(Strike(Lesson(Snares), 0, rim).Notes[0].Result.Value).OtherZone);
        Assert.Equal(new WrongZone(TimeSpan.Zero, rim), Strike(Lesson("SD.main | x--- ---- ---- ---- |"), 0, rim).Notes[0].Result.Value);
    }

    [Fact]
    public void Open_hi_hat_instead_of_closed_is_a_mistake()
    {
        var open = new Pad(Drum.HiHat, Opening: Opening.Open);

        Assert.Equal(new WrongOpening(TimeSpan.Zero, open), Strike(Lesson("HH | x--- ---- ---- ---- |"), 0, open).Notes[0].Result.Value);
    }

    [Fact]
    public void Unknown_opening_is_not_judged() =>
        Assert.IsType<NoteHit>(Strike(Lesson("HH | x--- ---- ---- ---- |"), 0, Drum.HiHat).Notes[0].Result.Value);

    [Fact]
    public void Hi_hat_pedal_is_never_extra_but_counts_when_required()
    {
        Assert.Empty(Strike(Lesson(Snares), 500, Drum.HiHatPedal).Extras);
        Assert.IsType<NoteHit>(Strike(Lesson("HF | x--- ---- ---- ---- |"), 0, Drum.HiHatPedal).Notes[0].Result.Value);
    }

    [Fact]
    public void Hit_in_a_rest_is_recorded_as_extra() =>
        Assert.Equal(6, Assert.Single(Strike(Lesson(Snares), 500, Drum.Crash).Extras).Tick, 3);

    [Fact]
    public void Percent_includes_extra_hits()
    {
        // 20 нот: 9 точно, 9 поздно, 2 пропущены, и 4 лишних удара.
        var score = Lesson("[1-5]\n" + Snares);
        for (var i = 0; i < 18; i++)
        {
            score = Strike(score, (i * 1000) + (i < 9 ? 0 : 50), Drum.Snare);
        }

        for (var i = 0; i < 4; i++)
        {
            score = Strike(score, (i * 1000) + 500, Drum.Crash);
        }

        var summary = ScoreSummary.Of(End(score));

        Assert.Equal(75, summary.SuccessPercent);
        Assert.Equal(50, summary.RhythmPercent);
        Assert.Equal(25, summary.MeanDelta.TotalMilliseconds, 3);
        Assert.Equal(25, summary.Spread.TotalMilliseconds, 3);
    }

    [Fact]
    public void No_hits_and_no_notes_give_no_percent() => Assert.Null(ScoreSummary.Of(Lesson(Snares)).SuccessPercent);

    [Theory]
    [InlineData(0, 30)]
    [InlineData(20, 30)]
    public void Calibration_takes_the_median(int noise, int expected)
    {
        var calibration = Enumerable.Range(0, 20).Aggregate(Calibration.Empty, (all, i) =>
            all.Add(TimeSpan.FromMilliseconds(i < 4 ? 300 : i == 10 ? 200 : 30 + (i % 2 == 0 ? noise : -noise))));

        var found = Assert.IsType<LatencyFound>(calibration.Result.Value);
        Assert.InRange(found.Latency.TotalMilliseconds, expected - noise, expected + noise);
    }

    [Fact]
    public void Uneven_hits_give_no_correction()
    {
        var calibration = Enumerable.Range(0, 20).Aggregate(Calibration.Empty, (all, i) => all.Add(TimeSpan.FromMilliseconds(i % 2 == 0 ? 80 : -80)));

        Assert.IsType<TooUneven>(calibration.Result.Value);
        Assert.Equal(new NeedMoreHits(20), Calibration.Empty.Result.Value);
    }

    private static Score Lesson(string bars, HitLevel level = HitLevel.Beginner, int tempo = 60)
    {
        var text = $"title: Т\ntempo: {tempo}\ntime: 4/4\n{(bars.StartsWith('[') ? "" : "[1]\n")}{bars}";
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse(text, "t").Value).Lesson;
        return Score.Start(lesson, HitWindows.Of(level), tick => lesson.TimeOf(0, tick, tempo));
    }

    private static Score Strike(Score score, double ms, Drum drum) => Strike(score, ms, new Pad(drum));

    private static Score Strike(Score score, double ms, Pad pad) =>
        score.Strike(new PlayedHit(TimeSpan.FromMilliseconds(ms), ms * 12 / 1000, new KnownPad(pad), 100));

    private static Score End(Score score) => score.Settle(TimeSpan.FromMinutes(1));
}
