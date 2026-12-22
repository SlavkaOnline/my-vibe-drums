using Drums.App;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class HitFilterTests
{
    private static readonly DrumKit Kit = DrumKit.Empty
        .Assign(new(Drum.Snare), [38, 39])
        .Assign(new(Drum.Snare, Zone.Rim), [40]);

    [Fact]
    public void Repeat_in_the_same_zone_is_dropped_until_the_interval_ends() =>
        Assert.Equal([0, 30], Passed(new(0, 30), (0, 38, 100), (29, 38, 100), (30, 38, 100)));

    [Theory]
    [InlineData(43, 27, 14, true)]
    [InlineData(82, 34, 8, true)]
    [InlineData(43, 27, 25, false)]
    [InlineData(120, 34, 8, false)]
    public void Weak_echo_right_after_a_hit_is_a_rebound(int gap, int first, int second, bool isDropped) =>
        Assert.Equal(isDropped ? [0] : [0, gap], Passed(FilterSettings.Default, (0, 38, first), (gap, 38, second)));

    [Fact]
    public void Another_note_of_the_same_zone_is_a_repeat_too() =>
        Assert.Equal([0], Passed(new(0, 30), (0, 38, 100), (10, 39, 100)));

    [Fact]
    public void Another_zone_is_not_a_repeat() =>
        Assert.Equal([0, 10], Passed(new(0, 30), (0, 38, 100), (10, 40, 100)));

    [Fact]
    public void Weak_hit_is_dropped_and_does_not_mask_the_next() =>
        Assert.Equal([5], Passed(new(20, 30), (0, 38, 19), (5, 38, 20)));

    [Fact]
    public void Zero_thresholds_disable_the_filter() =>
        Assert.Equal([0, 1, 1], Passed(new(0, 0), (0, 38, 1), (1, 38, 1), (1, 38, 1)));

    [Fact]
    public void Setup_check_counts_dropped_hits()
    {
        var setup = KitSetup.Start(Kit, new FilterSettings(0, 30))
            .Apply(Hit(0, 38, 100))
            .Apply(Hit(5, 38, 100));

        Assert.Equal(1, setup.Filtered);
        Assert.Equal(new KnownPad(new Pad(Drum.Snare)), setup.LastHit?.Value);
    }

    private static List<int> Passed(FilterSettings settings, params (int At, int Note, int Velocity)[] hits)
    {
        var filter = HitFilter.Start(settings);
        var passed = new List<int>();
        foreach (var (at, note, velocity) in hits)
        {
            var hit = Hit(at, note, velocity);
            (filter, var verdict) = filter.Check(hit, Kit.Recognize(note));
            if (verdict is HitPassed)
            {
                passed.Add(at);
            }
        }

        return passed;
    }

    private static NoteStruck Hit(int at, int note, int velocity) => new(TimeSpan.FromMilliseconds(at), 10, note, velocity);
}
