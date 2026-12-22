using Drums.App;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class MetronomeDeskTests
{
    private const string Kit = "NUX DM-310";
    private readonly ManualClock _clock = new();
    private readonly StubClickOutputs _outputs;
    private readonly StubModule _module = new("GarageBand Virtual In", "NUX DM-310 MIDI-OUT");

    public MetronomeDeskTests() => _outputs = new StubClickOutputs(_clock, "Наушники", Kit, "Динамики");

    [Theory]
    [InlineData(null)]
    [InlineData("NUX DM-310 MIDI-IN")]
    public void Сам_находит_звуковой_выход_установки(string? device)
    {
        using var desk = Open(AppSettings.Default with { Device = device });

        Assert.Equal(Kit, desk.State.Sound);
    }

    [Fact]
    public void Без_установки_берёт_системный_выход()
    {
        using var desk = new MetronomeDesk(_clock, _outputs, new StubModule(), AppSettings.Default);

        Assert.Equal("Наушники", desk.State.Sound);
    }

    [Fact]
    public void Другой_выход_включается_без_остановки_метронома()
    {
        using var desk = Open();
        desk.Press(MetronomeKey.Toggle);
        Select(desk, MetronomeRow.Sound);
        desk.Press(MetronomeKey.More);

        Assert.Equal([new AudioClick(Kit), new AudioClick("Динамики")], _outputs.Opened.Select(opened => opened.Target.Value));
        Assert.True(_outputs.Opened[0].Output.IsClosed);
        Assert.False(_outputs.Opened[1].Output.IsClosed);
        Assert.NotNull(desk.State.Position);
    }

    [Fact]
    public void Модуль_выбирается_только_когда_клик_услышан()
    {
        using var desk = Open();
        TryModule(desk);
        Assert.Equal(ClickSource.Computer, desk.State.Settings.Source);

        desk.Press(MetronomeKey.Down);
        desk.Press(MetronomeKey.Confirm);

        Assert.Equal(ClickSource.Module, desk.State.Settings.Source);
        Assert.Equal(ModuleNote.ClickCandidates[1], desk.State.Click);
    }

    [Fact]
    public void Если_клик_не_слышен_остаётся_звук_компьютера()
    {
        using var desk = Open();
        TryModule(desk);
        desk.Press(MetronomeKey.Refuse);

        Assert.Equal(ClickSource.Computer, desk.State.Settings.Source);
        Assert.Null(desk.State.Click);
        Assert.IsType<Adjusting>(desk.State.Stage.Value);
    }

    [Fact]
    public void Значения_не_выходят_за_пределы()
    {
        using var desk = Open(AppSettings.Default with { Metronome = MetronomeSettings.Default with { Tempo = 240, Volume = 100 } });
        desk.Press(MetronomeKey.More);
        Select(desk, MetronomeRow.Volume);
        desk.Press(MetronomeKey.More);

        Assert.Equal(240, desk.State.Settings.Tempo);
        Assert.Equal(100, desk.State.Settings.Volume);
    }

    [Fact]
    public void Пропавший_звук_останавливает_метроном_и_объясняется()
    {
        using var desk = Open();
        desk.Press(MetronomeKey.Toggle);
        _outputs.Opened[0].Output.Problem = "выход пропал";

        Assert.Equal("выход пропал", desk.State.Problem);
        Assert.Null(desk.State.Position);
        Assert.True(_outputs.Opened[0].Output.IsClosed);
    }

    private MetronomeDesk Open(AppSettings? settings = null) => new(_clock, _outputs, _module, settings ?? AppSettings.Default);

    private static void TryModule(MetronomeDesk desk)
    {
        Select(desk, MetronomeRow.Sound);
        desk.Press(MetronomeKey.More);
        desk.Press(MetronomeKey.More);
        Assert.IsType<TryingModule>(desk.State.Stage.Value);
    }

    private static void Select(MetronomeDesk desk, MetronomeRow row)
    {
        while (desk.State.Selected != row)
        {
            desk.Press(MetronomeKey.Down);
        }
    }
}
