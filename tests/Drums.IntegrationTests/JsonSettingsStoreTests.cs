using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Drums.Infrastructure;

namespace Drums.IntegrationTests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("drums-test-").FullName;

    private string FilePath => Path.Combine(_home, "settings.json");

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void Сохранённое_читается_без_потерь()
    {
        var kit = DrumKit.Empty
            .Assign(new Pad(Drum.Snare, Zone.Rim), [40, 37])
            .Assign(new Pad(Drum.HiHat, Zone.Edge, Opening.Open), [26]) with { Pedal = new PedalRange(4, 127, 0, 0.3) };

        var metronome = new MetronomeSettings(97, new TimeSignature(6, 8), ClickDivision.Triplets, false, 35, 3, ClickSource.Module, "NUX DM-310");
        new JsonSettingsStore(_home).Save(new AppSettings("NUX", kit, new ModuleNote(10, 76, 110), new FilterSettings(12, 45), metronome)
        {
            Level = HitLevel.Strict,
            Growth = new TempoGrowth(3, 90, 4),
            ShowLegend = false,
            Latency = ImmutableSortedDictionary<string, int>.Empty.Add("MIDI", 12).Add("NUX DM-310", 40),
            Draft = new SetupDraft(kit, 7),
        });

        var loaded = Assert.IsType<SettingsLoaded>(new JsonSettingsStore(_home).Load().Value).Settings;
        Assert.Equal("NUX", loaded.Device);
        Assert.Equal(kit.Pads, loaded.Kit.Pads);
        Assert.Equal(kit.Pedal, loaded.Kit.Pedal);
        Assert.Equal(new ModuleNote(10, 76, 110), loaded.Click);
        Assert.Equal(new FilterSettings(12, 45), loaded.Filter);
        Assert.Equal(metronome, loaded.Metronome);
        Assert.Equal(HitLevel.Strict, loaded.Level);
        Assert.False(loaded.ShowLegend);
        Assert.Equal(40, loaded.LatencyMs("NUX DM-310"));
        Assert.Equal(12, loaded.LatencyMs("MIDI"));
        Assert.Equal(7, loaded.Draft?.Step);
        Assert.Equal(kit.Pads, loaded.Draft?.Kit.Pads);
        Assert.Equal([FilePath], Directory.GetFiles(_home));
    }

    [Fact]
    public void Файл_без_фильтра_получает_значения_по_умолчанию()
    {
        File.WriteAllText(FilePath, "{ }");

        Assert.Equal(FilterSettings.Default, Assert.IsType<SettingsLoaded>(new JsonSettingsStore(_home).Load().Value).Settings.Filter);
    }

    [Theory]
    [InlineData("""{ "filter": { "minVelocity": 5, "retriggerMs": -1 } }""", "фильтр")]
    [InlineData("""{ "metronome": { "tempo": 500 } }""", "метроном")]
    [InlineData("""{ "metronome": { "unit": 3 } }""", "метроном")]
    [InlineData("""{ "latency": { "MIDI": 5000 } }""", "поправка")]
    [InlineData("""{ "draft": { "step": 1, "pads": [ { "note": 300, "drum": "Snare" } ] } }""", "300")]
    [InlineData("{", "")]
    [InlineData("""{ "pads": [ { "note": 38, "drum": "Snare" }, { "note": 38, "drum": "Kick" } ] }""", "38")]
    [InlineData("""{ "pads": [ { "note": 300, "drum": "Snare" } ] }""", "300")]
    [InlineData("""{ "pads": [ { "note": 38, "drum": "Гонг" } ] }""", "")]
    [InlineData("""{ "pedal": { "controller": 4, "closed": 5, "open": 5 } }""", "педал")]
    public void Ошибка_в_файле_объясняется(string json, string reason)
    {
        File.WriteAllText(FilePath, json);

        var broken = Assert.IsType<SettingsBroken>(new JsonSettingsStore(_home).Load().Value);

        Assert.Equal(FilePath, broken.Path);
        Assert.Contains(reason, broken.Reason);
    }
}
