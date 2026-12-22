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
    public void Finds_the_kit_audio_output_by_itself(string? device)
    {
        using var desk = Open(AppSettings.Default with { Device = device });

        Assert.Equal(Kit, desk.State.Sound);
    }

    [Fact]
    public void Without_a_kit_uses_the_system_output()
    {
        using var desk = new MetronomeDesk(_clock, _outputs, new StubModule(), AppSettings.Default);

        Assert.Equal("Наушники", desk.State.Sound);
    }

    [Fact]
    public void Another_output_is_switched_without_stopping()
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
    public void Module_is_chosen_only_when_the_click_was_heard()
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
    public void Computer_sound_stays_if_the_click_is_not_heard()
    {
        using var desk = Open();
        TryModule(desk);
        desk.Press(MetronomeKey.Refuse);

        Assert.Equal(ClickSource.Computer, desk.State.Settings.Source);
        Assert.Null(desk.State.Click);
        Assert.IsType<Adjusting>(desk.State.Stage.Value);
    }

    [Fact]
    public void Values_stay_within_limits()
    {
        using var desk = Open(AppSettings.Default with { Metronome = MetronomeSettings.Default with { Tempo = 240, Volume = 100 } });
        desk.Press(MetronomeKey.More);
        Select(desk, MetronomeRow.Volume);
        desk.Press(MetronomeKey.More);

        Assert.Equal(240, desk.State.Settings.Tempo);
        Assert.Equal(100, desk.State.Settings.Volume);
    }

    [Fact]
    public void Lost_sound_stops_the_metronome_and_is_explained()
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
