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
    public void Saved_settings_load_without_loss()
    {
        var kit = DrumKit.Empty
            .Assign(new Pad(Drum.Snare, Zone.Rim), [40, 37])
            .Assign(new Pad(Drum.HiHat, Zone.Edge, Opening.Open), [26]);

        var metronome = new MetronomeSettings(97, new TimeSignature(6, 8), ClickDivision.Triplets, false, 35, 3, ClickSource.Module, "NUX DM-310");
        new JsonSettingsStore(_home).Save(new AppSettings("NUX", kit, new ModuleNote(10, 76, 110), new FilterSettings(12, 45), metronome)
        {
            Level = HitLevel.Strict,
            Growth = new TempoGrowth(3, 90, 4),
            ShowLegend = false,
            Latency = ImmutableSortedDictionary<string, int>.Empty.Add("MIDI", 12).Add("NUX DM-310", 40),
            Draft = new SetupDraft(kit, new Pad(Drum.HiHat, Zone.Edge, Opening.Open)),
        });

        var loaded = Assert.IsType<SettingsLoaded>(new JsonSettingsStore(_home).Load().Value).Settings;
        Assert.Equal("NUX", loaded.Device);
        Assert.Equal(kit.Pads, loaded.Kit.Pads);
        Assert.Equal(new ModuleNote(10, 76, 110), loaded.Click);
        Assert.Equal(new FilterSettings(12, 45), loaded.Filter);
        Assert.Equal(metronome, loaded.Metronome);
        Assert.Equal(HitLevel.Strict, loaded.Level);
        Assert.False(loaded.ShowLegend);
        Assert.Equal(40, loaded.LatencyMs("NUX DM-310"));
        Assert.Equal(12, loaded.LatencyMs("MIDI"));
        Assert.Equal(new Pad(Drum.HiHat, Zone.Edge, Opening.Open), loaded.Draft?.At);
        Assert.Equal(kit.Pads, loaded.Draft?.Kit.Pads);
        Assert.Equal([FilePath], Directory.GetFiles(_home));
    }

    [Theory]
    [InlineData(8, Drum.FloorTom, Zone.Rim)]
    [InlineData(9, Drum.HiHatPedal, Zone.Main)]
    [InlineData(10, Drum.HiHatPedal, Zone.Main)]
    [InlineData(16, Drum.Crash, Zone.Edge)]
    [InlineData(18, Drum.Ride, Zone.Edge)]
    [InlineData(99, Drum.Ride, Zone.Edge)]
    public void Draft_saved_by_zone_number_resumes_at_the_same_zone(int step, Drum drum, Zone zone)
    {
        File.WriteAllText(FilePath, $$"""{ "draft": { "step": {{step}}, "pads": [ { "note": 36, "drum": "Kick" } ], "pedal": null } }""");

        var draft = Assert.IsType<SettingsLoaded>(new JsonSettingsStore(_home).Load().Value).Settings.Draft;

        Assert.Equal(new Pad(drum, zone), draft?.At);
        Assert.Equal([new(36, new Pad(Drum.Kick))], draft?.Kit.Pads);
    }

    [Fact]
    public void File_without_filter_gets_defaults()
    {
        File.WriteAllText(FilePath, "{ }");

        var settings = Assert.IsType<SettingsLoaded>(new JsonSettingsStore(_home).Load().Value).Settings;
        Assert.Equal(FilterSettings.Default, settings.Filter);
        Assert.Equal(HitLevel.Beginner, settings.Level);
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
    public void File_error_is_explained(string json, string reason)
    {
        File.WriteAllText(FilePath, json);

        var broken = Assert.IsType<SettingsBroken>(new JsonSettingsStore(_home).Load().Value);

        Assert.Equal(FilePath, broken.Path);
        Assert.Contains(reason, broken.Reason);
    }
}
