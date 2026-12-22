using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class RecordingTests
{
    private static readonly DrumKit Kit = DrumKit.Empty.Assign(new(Drum.Snare), [38]);
    private readonly ManualClock _clock = new();
    private readonly ScriptedDrumInput _input;
    private readonly RecordingClickOutput _clicks;

    public RecordingTests()
    {
        _input = new ScriptedDrumInput(_clock);
        _clicks = new RecordingClickOutput(_clock);
    }

    [Fact]
    public void Exactly_the_asked_bars_are_recorded_after_the_count_in()
    {
        // 60 в минуту: доля длится секунду, такт 2/4 - две.
        var recording = Start(latencyMs: 0);
        UntilTick(recording, -12);
        _input.Strike(38);
        UntilTick(recording, -1);
        _input.Strike(38);
        UntilTick(recording, 24);
        _input.Strike(38);
        Assert.IsType<RecordingBars>(recording.Snapshot.Stage.Value);
        UntilTick(recording, 48);
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        _input.Strike(38);
        recording.Pump();

        Assert.IsType<Recorded>(recording.Snapshot.Stage.Value);
        Assert.Equal([-1, 24], recording.Snapshot.Notes.Select(note => Math.Round(note.Tick)));
        Assert.Equal(6, _clicks.Clicks.Count);
    }

    [Fact]
    public void Latency_is_subtracted()
    {
        var recording = Start(latencyMs: 100);
        UntilTick(recording, 12);
        _input.Strike(38);
        recording.Pump();

        Assert.Equal(12, Assert.Single(recording.Snapshot.Notes).Tick, 0.2);
    }

    [Fact]
    public void Unplugging_stops_the_recording_with_a_reason()
    {
        var recording = Start(latencyMs: 0);
        _input.Unplug();
        recording.Pump();

        Assert.IsType<RecordingLost>(recording.Snapshot.Stage.Value);
    }

    [Fact]
    public void Desk_explains_why_it_cannot_record()
    {
        var inputs = new StubDrumInputs(_clock);
        using var noKit = Desk(inputs, AppSettings.Default);
        noKit.Press(RecordKey.Toggle);
        Assert.Contains("настройку установки", noKit.State.Problem);

        using var unplugged = Desk(inputs, AppSettings.Default with { Kit = Kit, Device = "NUX DM-310" });
        unplugged.Press(RecordKey.Toggle);
        Assert.Contains("не подключена", unplugged.State.Problem);
    }

    [Fact]
    public void Desk_starts_from_metronome_settings_and_changes_them()
    {
        using var desk = Desk(new StubDrumInputs(_clock), AppSettings.Default);
        desk.Press(RecordKey.More);
        desk.Press(RecordKey.Down);
        desk.Press(RecordKey.Less);
        desk.Press(RecordKey.Down);
        desk.Press(RecordKey.More);

        Assert.Equal(new RecordPlan(81, new(3, 4), Bars: 3, CountInBars: 1), desk.State.Plan);
    }

    private RecordDesk Desk(StubDrumInputs inputs, AppSettings settings) =>
        new(_clock, inputs, new StubClickOutputs(_clock, "Динамики"), new StubModule(), TimeProvider.System, settings);

    private Recording Start(int latencyMs) => new(
        _clock, _input, new EchoTracker(_clicks, new AudioClick("x")), new RecordPlan(60, new(2, 4), Bars: 2, CountInBars: 1),
        MetronomeSettings.Default, TimeSpan.FromMilliseconds(latencyMs), Kit, FilterSettings.Default);

    private void UntilTick(Recording recording, double tick)
    {
        while (recording.Snapshot.Tick < tick)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(5));
            recording.Pump();
        }
    }
}
