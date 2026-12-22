using Drums.Core;

namespace Drums.UnitTests;

public sealed class ClickTrackTests
{
    private static readonly TimeSignature FourFour = new(4, 4);

    [Theory]
    [InlineData(4, 4, ClickDivision.Quarters, "A...B...B...B...")]
    [InlineData(3, 4, ClickDivision.Eighths, "A.s.B.s.B.s.")]
    [InlineData(2, 4, ClickDivision.Sixteenths, "AsssBsss")]
    [InlineData(6, 8, ClickDivision.Quarters, "A.s.s.B.s.s.")]
    [InlineData(6, 8, ClickDivision.Triplets, "A.s.s.B.s.s.")]
    [InlineData(7, 8, ClickDivision.Quarters, "A.B.B.B.B.B.B.")]
    public void Bar_pattern(int beats, int unit, ClickDivision division, string sixteenths)
    {
        var track = new ClickTrack(new TimeSignature(beats, unit), division, Accent: true);

        var line = Enumerable.Repeat('.', sixteenths.Length).ToArray();
        foreach (var click in track.Between(0, track.Time.BarTicks))
        {
            line[click.Tick / 3] = click.Kind switch { ClickKind.Accent => 'A', ClickKind.Beat => 'B', _ => 's' };
        }

        Assert.Equal(sixteenths, new string(line));
    }

    [Fact]
    public void Triplets_split_a_quarter_into_three() =>
        Assert.Equal([0, 4, 8, 12], new ClickTrack(FourFour, ClickDivision.Triplets, true).Between(0, 13).Select(click => click.Tick));

    [Fact]
    public void Without_accent_the_first_beat_is_like_the_others() =>
        Assert.All(new ClickTrack(FourFour, ClickDivision.Quarters, false).Between(0, 96), click => Assert.Equal(ClickKind.Beat, click.Kind));

    [Fact]
    public void Count_in_ends_right_before_the_first_beat()
    {
        var track = new ClickTrack(FourFour, ClickDivision.Quarters, true, CountInBars: 1);

        Assert.Equal([-48, -36, -24, -12, 0], track.Between(-1000, 1).Select(click => click.Tick));
    }

    [Fact]
    public void Click_mutes_two_bars_of_four_but_count_in_is_always_heard()
    {
        var track = new ClickTrack(FourFour, ClickDivision.Quarters, true, CountInBars: 1, new Muting(2, 2));

        Assert.Equal([-1, 0, 1, 4, 5], track.Between(-48, 8 * 48).Select(click => (int)Math.Floor(click.Tick / 48.0)).Distinct());
    }

    [Fact]
    public void Tempo_change_does_not_move_what_was_played()
    {
        var before = Timeline.Start(TimeSpan.FromSeconds(10), 0, 60);
        var after = before.ChangeTempo(48, 120);

        Assert.Equal(before.TimeOf(36), after.TimeOf(36));
        Assert.Equal(TimeSpan.FromSeconds(14), after.TimeOf(48));
        Assert.Equal(TimeSpan.FromSeconds(16), after.TimeOf(96));
        Assert.Equal(96, after.TickAt(TimeSpan.FromSeconds(16)), 6);
        Assert.Equal(24, after.TickAt(TimeSpan.FromSeconds(12)), 6);
    }

    [Theory]
    [InlineData(100, 70, 70)]
    [InlineData(85, 50, 43)]
    [InlineData(40, 50, 30)]
    [InlineData(200, 150, 240)]
    public void Lesson_tempo_in_percent(int tempo, int percent, int expected) =>
        Assert.Equal(expected, new Lesson("a", "a", tempo, FourFour, false, new Own(), []).TempoAt(percent));
}
