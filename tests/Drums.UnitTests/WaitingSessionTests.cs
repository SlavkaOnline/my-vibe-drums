using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class WaitingSessionTests
{
    private const int Kick = 36;
    private const int Snare = 38;
    private const int Rim = 40;
    private const int HiHat = 42;
    private const int OpenHiHat = 46;
    private const int Pedal = 44;
    private const int Crash = 49;

    private static readonly DrumKit Kit = DrumKit.Empty
        .Assign(new(Drum.Kick), [Kick]).Assign(new(Drum.Snare), [Snare]).Assign(new(Drum.Snare, Zone.Rim), [Rim])
        .Assign(new(Drum.HiHat, Zone.Main, Opening.Closed), [HiHat]).Assign(new(Drum.HiHat, Zone.Main, Opening.Open), [OpenHiHat])
        .Assign(new(Drum.HiHatPedal), [Pedal]).Assign(new(Drum.Crash), [Crash]);

    private readonly ManualClock _clock = new();
    private readonly ScriptedDrumInput _input;

    public WaitingSessionTests() => _input = new ScriptedDrumInput(_clock);

    [Theory]
    [InlineData(Kick, HiHat)]
    [InlineData(HiHat, Kick)]
    public void Moves_on_after_all_notes_of_the_beat_in_any_order(int first, int second)
    {
        var session = Start("HH | x--- x--- |\nBD | x--- ---- |");
        Strike(session, first);
        Assert.Equal(0, session.Snapshot.Tick);

        Strike(session, second);
        Assert.Equal(12, session.Snapshot.Tick);
    }

    [Fact]
    public void Wrong_drum_is_shown_and_the_cursor_stays()
    {
        var session = Start("SD | x--- x--- |");
        Strike(session, Crash);
        Assert.Equal(0, session.Snapshot.Tick);
        Assert.Single(session.Snapshot.Score.Extras);

        Strike(session, Snare);
        Assert.Equal(12, session.Snapshot.Tick);
        Assert.Empty(session.Snapshot.Score.Extras);

        Strike(session, Snare);
        Assert.Equal(new Finished(Complete: true), session.Snapshot.Stage.Value);
        Assert.Equal((2, 1), (session.Snapshot.Passes[0].Summary.Hits, session.Snapshot.Passes[0].Summary.Extras));
    }

    [Fact]
    public void Time_does_not_matter()
    {
        var session = Start("SD | x--- x--- |");
        _clock.Advance(TimeSpan.FromHours(1));
        Strike(session, Snare);

        Assert.Equal(new NoteHit(Timing.Perfect, TimeSpan.Zero, 100, false), session.Snapshot.Score.Notes[0].Result.Value);
    }

    [Fact]
    public void Required_zone_and_opening_are_awaited()
    {
        var session = Start("SD.rim | x--- ---- |\nHH | ---- o--- |");
        Strike(session, Snare);
        Assert.IsType<WrongZone>(session.Snapshot.Score.Notes[0].Result.Value);
        Strike(session, Rim);

        Strike(session, HiHat);
        Assert.IsType<WrongOpening>(session.Snapshot.Score.Notes[1].Result.Value);
        Strike(session, OpenHiHat);

        Assert.Equal(new Finished(Complete: true), session.Snapshot.Stage.Value);
    }

    [Fact]
    public void Drums_missing_from_the_setup_are_not_awaited()
    {
        var session = Start("RD | x--- ---- |\nSD | ---- x--- |");

        Assert.Equal(12, session.Snapshot.Tick);
    }

    [Fact]
    public void Foot_closing_the_hi_hat_is_not_a_mistake()
    {
        var session = Start("SD | x--- x--- |");
        Strike(session, Pedal);

        Assert.Empty(session.Snapshot.Score.Extras);
    }

    [Fact]
    public void Looped_bars_start_again_until_stopped()
    {
        var session = Start("SD | x--- x--- |", passes: 0);
        Strike(session, Snare);
        Strike(session, Snare);
        Assert.Equal((1, 0.0), (session.Snapshot.Pass, session.Snapshot.Tick));
        Assert.IsType<Pending>(session.Snapshot.Score.Notes[0].Result.Value);

        Strike(session, Snare);
        session.Stop();
        Assert.Equal([true, false], session.Snapshot.Passes.Select(pass => pass.IsComplete));
    }

    [Fact]
    public void Unplugging_pauses_and_a_new_connection_resumes_at_the_same_note()
    {
        var session = Start("SD | x--- x--- |");
        Strike(session, Snare);
        _input.Unplug();
        session.Pump();
        Assert.NotNull(Assert.IsType<Paused>(session.Snapshot.Stage.Value).Problem);

        session.Resume(new ScriptedDrumInput(_clock));
        Assert.IsType<PlayingLesson>(session.Snapshot.Stage.Value);
        Assert.Equal(12, session.Snapshot.Tick);
    }

    private WaitingSession Start(string bar, int passes = 1)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 2/4\n[1]\n{bar}", "t").Value).Lesson;
        return new WaitingSession(_input, lesson, new WaitForNotes(0, 1, passes), 60, Kit, FilterSettings.Default);
    }

    private void Strike(WaitingSession session, int note)
    {
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        _input.Strike(note);
        session.Pump();
    }
}
