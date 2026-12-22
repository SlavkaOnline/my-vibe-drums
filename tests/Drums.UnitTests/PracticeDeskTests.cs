using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class PracticeDeskTests
{
    private readonly ManualClock _clock = new();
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
    public void Пробел_начинает_ставит_на_паузу_и_продолжает()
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
    public void Темп_и_уровень_меняются_только_между_прохождениями()
    {
        using var desk = Open(_settings);
        desk.Press(PracticeKey.Left);
        desk.Press(PracticeKey.Up);
        desk.Press(PracticeKey.Toggle);
        desk.Press(PracticeKey.Left);
        desk.Press(PracticeKey.Up);

        Assert.Equal((59, HitLevel.Medium), (desk.State.Plan.Tempo, desk.State.Plan.Level));
        Assert.Equal(59, desk.State.Run?.Tempo);
        Assert.Equal(HitLevel.Medium, desk.Settings.Level);
    }

    [Fact]
    public void Длина_отсчёта_выбирается_на_экране_урока_и_запоминается()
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
    public void Повтор_и_авторост_выбираются_в_списке_настроек()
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
    public void Выдернутый_кабель_можно_вернуть_и_продолжить()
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
    public void Закрытие_экрана_закрывает_звук()
    {
        var desk = Open(_settings);
        desk.Press(PracticeKey.Toggle);
        desk.Dispose();

        Assert.True(_outputs.Opened.Single().Output.IsClosed);
    }

    [Fact]
    public void Называет_барабаны_которых_нет_в_настройке()
    {
        using var desk = Open(_settings);

        Assert.Equal([Drum.Kick], desk.State.NotSetUp);
    }

    private PracticeDesk Open(AppSettings settings) => new(
        _clock, _inputs, _outputs, new StubModule("NUX DM-310 MIDI-OUT"), settings,
        Assert.IsType<ParsedLesson>(LessonFormat.Parse("title: Т\ntempo: 60\ntime: 4/4\n[1]\nSD | x--- x--- x--- x--- |\nBD | x--- ---- ---- ---- |", "t").Value).Lesson);
}
