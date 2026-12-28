using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class PracticeDeskTests
{
    private readonly ManualClock _clock = new();
    private readonly MemoryHistory _history = new();
    private readonly StubDrumInputs _inputs;
    private readonly StubClickOutputs _outputs;
    private readonly AppSettings _settings = AppSettings.Default with
    {
        Device = "NUX DM-310 MIDI-IN",
        Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]),
    };

    public PracticeDeskTests()
    {
        _inputs = new StubDrumInputs(_clock, "GarageBand Virtual Out", "NUX DM-310 MIDI-IN");
        _outputs = new StubClickOutputs(_clock, "NUX DM-310");
    }

    [Fact]
    public void Space_starts_pauses_and_resumes()
    {
        using var desk = Open(_settings);
        Assert.Null(desk.State.Run);

        desk.Press(PracticeKey.Toggle);
        Assert.IsType<CountingIn>(desk.State.Run?.Stage.Value);
        desk.Press(PracticeKey.Toggle);
        Assert.Equal(new Paused(null), desk.State.Run?.Stage.Value);
        desk.Press(PracticeKey.Toggle);
        Assert.IsType<CountingIn>(desk.State.Run?.Stage.Value);
        desk.Press(PracticeKey.Stop);
        Assert.Equal(new Finished(false), desk.State.Run?.Stage.Value);
        Assert.False(desk.State.IsActive);
    }

    [Fact]
    public void Tempo_changes_even_while_playing_but_level_does_not()
    {
        using var desk = Open(_settings);
        desk.Press(PracticeKey.Slower);
        desk.Press(PracticeKey.Up);
        desk.Press(PracticeKey.Toggle);
        desk.Press(PracticeKey.Up);
        desk.Press(PracticeKey.Slower);
        desk.Press(PracticeKey.Left);

        Assert.Equal((57, HitLevel.Medium), (desk.State.Plan.Tempo, desk.State.Plan.Level));
        Assert.Equal((57, null), (desk.State.Run!.Tempo, desk.State.Run.NextTempo));
        Assert.Equal(HitLevel.Medium, desk.Settings.Level);

        desk.Press(PracticeKey.Toggle);
        desk.Press(PracticeKey.Faster);
        Assert.Equal(58, desk.State.Run!.Tempo);
        Assert.IsType<Paused>(desk.State.Run.Stage.Value);
    }

    [Fact]
    public void Tempo_is_set_by_number_before_playing_and_on_pause()
    {
        using var desk = Open(_settings);
        desk.SetTempo(72);
        Assert.Equal(72, desk.State.Plan.Tempo);

        desk.Press(PracticeKey.Toggle);
        desk.SetTempo(80);
        Assert.Equal((80, null), (desk.State.Run!.Tempo, desk.State.Run.NextTempo));

        desk.Press(PracticeKey.Toggle);
        desk.SetTempo(75);
        Assert.Equal((75, 75), (desk.State.Run!.Tempo, desk.State.Plan.Tempo));
    }

    [Fact]
    public void Tempo_set_while_playing_starts_with_the_next_bar()
    {
        using var desk = Open(_settings, "[1-4]\nSD | x--- ---- ---- ---- |");
        desk.Press(PracticeKey.Toggle);
        _clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(SpinWait.SpinUntil(() => desk.State.Run?.Stage is PlayingLesson, TimeSpan.FromSeconds(5)));

        desk.SetTempo(65);
        Assert.Equal((60, 65), (desk.State.Run!.Tempo, desk.State.Run.NextTempo));
        desk.SetTempo(70);
        Assert.Equal((60, 70), (desk.State.Run!.Tempo, desk.State.Run.NextTempo));
    }

    [Theory]
    [InlineData(500, 240)]
    [InlineData(-5, 30)]
    public void Tempo_set_by_number_stays_within_limits(int asked, int expected)
    {
        using var desk = Open(_settings);
        desk.SetTempo(asked);

        Assert.Equal(expected, desk.State.Plan.Tempo);
    }

    [Fact]
    public void Whole_lesson_is_looped_until_stopped()
    {
        using var desk = Open(_settings, "[1-4]\nSD | x--- ---- ---- ---- |");
        desk.Press(PracticeKey.Forward);
        desk.LoopWhole(true);
        desk.LoopWhole(true);
        Assert.Equal(new LoopedBars(0, 4, 0, null), desk.State.Plan.Mode.Value);

        desk.Press(PracticeKey.Toggle);
        desk.LoopWhole(false);
        Assert.True(desk.State.Plan.IsLoop);

        desk.Press(PracticeKey.Stop);
        desk.LoopWhole(false);
        Assert.IsType<WholeLesson>(desk.State.Plan.Mode.Value);
    }

    [Fact]
    public void Plain_arrows_change_tempo_and_the_whole_lesson_is_played()
    {
        using var desk = Open(_settings, "[1-4]\nSD | x--- ---- ---- ---- |");
        Press(desk, PracticeKey.Right, PracticeKey.Right, PracticeKey.Left, PracticeKey.Toggle);

        Assert.Equal(61, desk.State.Run!.Tempo);
        Assert.IsType<WholeLesson>(desk.State.Plan.Mode.Value);
    }

    [Theory]
    [InlineData("", ClickPlan.Always, null, null)]
    [InlineData("mute: 3/1\n", ClickPlan.Alternates, 3, 1)]
    [InlineData("mute: 0/1\n", ClickPlan.CountInOnly, 0, 1)]
    public void Lesson_chooses_where_the_click_is_silent(string field, ClickPlan click, int? audible, int? silent)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 4/4\n{field}[1]\nSD | x--- ---- ---- ---- |", "t").Value).Lesson;
        var plan = PracticePlan.For(lesson, _settings);

        Assert.Equal(click, plan.Click);
        Assert.Equal(audible is { } on ? new Muting(on, silent!.Value) : null, plan.Muting);
        Assert.Equal(lesson.Muting, Assert.IsType<ParsedLesson>(LessonFormat.Parse(LessonFormat.Write(lesson), "t").Value).Lesson.Muting);
    }

    [Fact]
    public void Shifted_arrows_pick_bars_to_repeat()
    {
        using var desk = Open(_settings, "[1-4]\nSD | x--- ---- ---- ---- |");

        Assert.Equal((1, 1), Picked(PracticeKey.Forward));
        Assert.Equal((2, 2), Picked(PracticeKey.Forward));
        Assert.Equal((2, 3), Picked(PracticeKey.Widen));
        Assert.Equal((3, 4), Picked(PracticeKey.Forward));
        Assert.Equal((3, 4), Picked(PracticeKey.Forward));
        Assert.Equal((2, 3), Picked(PracticeKey.Back));
        Assert.Equal((2, 2), Picked(PracticeKey.Narrow));
        Assert.Equal((2, 2), Picked(PracticeKey.Narrow));
        Assert.Null(Picked(PracticeKey.Stop));
        Assert.Equal((4, 4), Picked(PracticeKey.Back));

        desk.Press(PracticeKey.Toggle);
        Assert.Equal(new LoopedBars(3, 4, 0, null), desk.State.Plan.Mode.Value);
        Assert.Equal(3 * desk.State.Lesson.Time.BarTicks, desk.State.Run?.StartTick);

        (int From, int To)? Picked(PracticeKey key)
        {
            desk.Press(key);
            return desk.State.Plan is { IsLoop: true } plan ? (plan.FromBar, plan.ToBar) : null;
        }
    }

    [Fact]
    public void Picking_starts_anew_when_the_whole_lesson_is_repeated()
    {
        using var desk = Open(_settings, "[1-4]\nSD | x--- ---- ---- ---- |");
        Press(desk, PracticeKey.Setup, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Right, PracticeKey.Stop);
        Assert.True(desk.State.Plan is { IsLoop: true, FromBar: 1, ToBar: 4 });

        desk.Press(PracticeKey.Forward);

        Assert.True(desk.State.Plan is { IsLoop: true, FromBar: 1, ToBar: 1 });
    }

    [Fact]
    public void Count_in_is_chosen_on_the_lesson_screen_and_remembered()
    {
        using var desk = Open(_settings);
        desk.CountIn(2);
        desk.Press(PracticeKey.Toggle);
        desk.CountIn(4);

        Assert.Equal(-2 * 48, desk.State.Run!.Tick, tolerance: 3);
        Assert.Equal(2, desk.State.Plan.CountInBars);
        Assert.Equal(2, desk.Settings.Metronome.CountInBars);
    }

    [Fact]
    public void Loop_and_tempo_growth_are_chosen_in_the_settings_list()
    {
        using var desk = Open(_settings);
        desk.Press(PracticeKey.Setup);
        Assert.Equal(PlanField.Tempo, desk.State.Selected);

        Press(desk, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Right);
        Press(desk, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Right);
        Press(desk, PracticeKey.Down, PracticeKey.Right);

        Assert.True(desk.State.Plan is { IsLoop: true, Grows: true, FromBar: 1, ToBar: 1 });
        Assert.Equal(6, desk.Settings.Growth.Step);
        Assert.Equal(new LoopedBars(0, 1, 0, new TempoRamp(new(6, 85, 2), 42, 78)), desk.State.Plan.Mode.Value);

        desk.Press(PracticeKey.Stop);
        Assert.Null(desk.State.Selected);
        Assert.Null(desk.State.Run);
    }

    private static void Press(PracticeDesk desk, params PracticeKey[] keys) => Array.ForEach(keys, desk.Press);

    [Fact]
    public void Practice_is_saved_and_the_result_is_compared_with_the_previous_one()
    {
        using var desk = Open(_settings);
        PlayFirstBeat(desk);
        Assert.Null(desk.State.Outcome!.Previous);
        PlayFirstBeat(desk);

        Assert.Equal(2, _history.Records.Count);
        Assert.All(_history.Records, record => Assert.False(record.IsComplete));
        Assert.Equal(PastPractice.Of(_history.Records[0]), desk.State.Outcome!.Previous);
        Assert.True(desk.State.ShowsOutcome);

        desk.Press(PracticeKey.Stop);
        Assert.False(desk.State.ShowsOutcome);
    }

    [Fact]
    public void Waiting_needs_no_click_output()
    {
        using var desk = Open(_settings);
        Press(desk, PracticeKey.Setup, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Down, PracticeKey.Right);
        Assert.Equal([PlanField.Loop, PlanField.Wait], desk.State.Plan.Fields);
        Assert.Equal(new WaitForNotes(0, 1, 1), desk.State.Plan.Mode.Value);

        desk.Press(PracticeKey.Toggle);

        Assert.IsType<PlayingLesson>(desk.State.Run?.Stage.Value);
        Assert.Empty(_outputs.Opened);
    }

    [Fact]
    public void Stopping_during_count_in_saves_nothing()
    {
        using (var desk = Open(_settings))
        {
            desk.Press(PracticeKey.Toggle);
            desk.Press(PracticeKey.Stop);
        }

        Assert.Empty(_history.Records);
    }

    [Fact]
    public void Unavailable_history_does_not_hide_the_result()
    {
        _history.Broken = "диск полон";
        using var desk = Open(_settings);
        PlayFirstBeat(desk);

        Assert.Contains("диск полон", desk.State.Outcome!.HistoryProblem);
        Assert.Equal(1, desk.State.Outcome.Report.Summary.Hits);
    }

    [Fact]
    public void Weak_bar_is_looped_alone_with_one_key()
    {
        using var desk = Open(_settings, "[1-2]\nSD | x--- x--- x--- x--- |");
        desk.Press(PracticeKey.Toggle);
        _clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(SpinWait.SpinUntil(() => desk.State.Outcome is not null, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, desk.State.Outcome!.Report.WorstBar);

        desk.Press(PracticeKey.Setup);

        Assert.True(desk.State is { IsActive: true, Outcome: null, Plan: { IsLoop: true, FromBar: 1, ToBar: 1 } });
    }

    private void PlayFirstBeat(PracticeDesk desk)
    {
        desk.Press(PracticeKey.Toggle);
        _clock.Advance(desk.State.Run!.Score.Notes[0].At - _clock.Now);
        _inputs.Connected[^1].Strike(38);
        Assert.True(SpinWait.SpinUntil(() => desk.State.Run!.Score.Notes.Exists(note => note.Result is NoteHit), TimeSpan.FromSeconds(5)));
        desk.Press(PracticeKey.Stop);
        Assert.True(SpinWait.SpinUntil(() => desk.State.Outcome is not null, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Unplugged_cable_can_be_reconnected_to_continue()
    {
        using var desk = Open(_settings);
        desk.Press(PracticeKey.Toggle);
        _inputs.Connected[0].Unplug();
        Assert.True(SpinWait.SpinUntil(() => desk.State.Run?.Stage is Paused, TimeSpan.FromSeconds(5)));

        _inputs.Ports = [];
        desk.Press(PracticeKey.Toggle);
        Assert.Contains("не подключена", desk.State.Problem);
        Assert.IsType<Paused>(desk.State.Run?.Stage.Value);

        _inputs.Ports = ["NUX DM-310 MIDI-IN"];
        desk.Press(PracticeKey.Toggle);
        Assert.Null(desk.State.Problem);
        Assert.IsType<CountingIn>(desk.State.Run?.Stage.Value);
    }

    [Fact]
    public void Closing_the_screen_closes_the_sound()
    {
        var desk = Open(_settings);
        desk.Press(PracticeKey.Toggle);
        desk.Dispose();

        Assert.True(_outputs.Opened.Single().Output.IsClosed);
    }

    [Fact]
    public void Names_drums_missing_from_the_setup()
    {
        using var desk = Open(_settings);

        Assert.Equal([Drum.Kick], desk.State.NotSetUp);
    }

    private PracticeDesk Open(AppSettings settings, string bars = "[1]\nSD | x--- x--- x--- x--- |\nBD | x--- ---- ---- ---- |") => new(
        _clock, _inputs, _outputs, new StubModule("NUX DM-310 MIDI-OUT"), _history, TimeProvider.System, settings,
        Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 4/4\n{bars}", "t").Value).Lesson);
}
