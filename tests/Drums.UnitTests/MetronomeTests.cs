using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class MetronomeTests
{
    private static readonly ClickTrack Track = new(new TimeSignature(4, 4), ClickDivision.Quarters, true);
    private readonly ManualClock _clock = new();
    private readonly RecordingClickOutput _output;
    private readonly Metronome _metronome;

    public MetronomeTests()
    {
        _output = new RecordingClickOutput(_clock);
        _metronome = new Metronome(_clock, _output);
    }

    [Fact]
    public void Deviation_does_not_build_up_over_ten_minutes()
    {
        _metronome.Start(Track, tempo: 97, volume: 80);
        Play(TimeSpan.FromMinutes(10));

        var clicks = _output.Clicks;
        Assert.InRange(clicks.Count, 970, 971);
        var last = clicks[0].At + TimeSpan.FromMinutes((clicks.Count - 1) / 97.0);
        Assert.InRange((clicks[^1].At - last).TotalMilliseconds, -0.01, 0.01);
    }

    [Fact]
    public void Tempo_change_while_playing_neither_loses_nor_repeats_clicks()
    {
        _metronome.Start(Track, 60, 80);
        Play(TimeSpan.FromSeconds(4.5));
        _metronome.Change(Track, 120, 40);
        Play(TimeSpan.FromSeconds(4));

        var gaps = _output.Clicks.Zip(_output.Clicks.Skip(1), (one, two) => Math.Round((two.At - one.At).TotalSeconds, 3)).ToList();
        Assert.Equal([1, 1, 1, 1], gaps.Take(4));
        Assert.InRange(gaps[4], 0.5, 1);
        Assert.All(gaps.Skip(5), gap => Assert.Equal(0.5, gap));
        Assert.Equal(40, _output.Clicks[^1].Volume);
    }

    [Fact]
    public void Future_clicks_are_silent_after_stop()
    {
        _metronome.Start(Track, 240, 80);
        Play(TimeSpan.FromSeconds(1));
        _metronome.Stop();
        Play(TimeSpan.FromSeconds(1));

        Assert.All(_output.Clicks, click => Assert.True(click.At <= TimeSpan.FromSeconds(1)));
        Assert.Null(_metronome.Position);
    }

    [Fact]
    public void Clicks_missed_during_sleep_do_not_play_in_a_burst()
    {
        _metronome.Start(Track, 120, 80);
        _clock.Advance(TimeSpan.FromMinutes(1));
        _metronome.Pump();

        Assert.InRange(_output.Clicks.Count(click => click.At > TimeSpan.FromSeconds(1)), 0, 1);
    }

    [Fact]
    public void Position_shows_bar_and_beat()
    {
        _metronome.Start(Track, 60, 80);
        Play(TimeSpan.FromSeconds(6));

        Assert.Equal(new MetronomePosition(2, 2), _metronome.Position);
    }

    [Fact]
    public void Hit_on_the_same_note_after_the_echo_is_still_a_hit()
    {
        var echo = ClickEcho.For(new ModuleNote(10, 37, 110)).Add(TimeSpan.FromSeconds(1));

        var (next, returned) = echo.Check(Hit(1.004, 37));

        Assert.True(returned);
        Assert.False(next.Check(Hit(1.01, 37)).IsEcho);
        Assert.False(echo.Check(Hit(1.004, 38)).IsEcho);
        Assert.False(echo.Check(Hit(1.2, 37)).IsEcho);
        Assert.False(echo.Check(Hit(0.9, 37)).IsEcho);
    }

    private static NoteStruck Hit(double seconds, int note) => new(TimeSpan.FromSeconds(seconds), 10, note, 100);

    private void Play(TimeSpan time)
    {
        var step = TimeSpan.FromMilliseconds(20);
        for (var played = TimeSpan.Zero; played < time; played += step)
        {
            _clock.Advance(step);
            _metronome.Pump();
        }
    }
}
