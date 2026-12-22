using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Drums.App;
using Drums.Core;

namespace Drums.Infrastructure;

/// <summary>Настройки в файле settings.json, который можно править вручную.</summary>
public sealed class JsonSettingsStore(string home) : ISettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path = Path.Combine(home, "settings.json");

    public SettingsResult Load()
    {
        try
        {
            var file = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(_path), Json) ?? new SettingsFile();
            return Problem(file) is { } problem ? new SettingsBroken(_path, problem) : new SettingsLoaded(ToSettings(file));
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return new SettingsMissing();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return new SettingsBroken(_path, error.Message);
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(home);

        // Запись через соседний файл: сбой посередине не испортит прежние настройки.
        var draft = _path + ".tmp";
        File.WriteAllText(draft, JsonSerializer.Serialize(ToFile(settings), Json));
        File.Move(draft, _path, overwrite: true);
    }

    private static string? Problem(SettingsFile file)
    {
        return PadsProblem(file.Pads ?? [])
            ?? (file.Draft is { } draft ? PadsProblem(draft.Pads ?? []) : null)
            ?? OtherProblem(file);
    }

    private static string? PadsProblem(List<PadLine> pads)
    {
        if (pads.FirstOrDefault(pad => pad.Note is < 0 or > 127) is { } outside)
        {
            return $"нота {outside.Note} вне диапазона 0-127";
        }

        if (pads.GroupBy(pad => pad.Note).FirstOrDefault(group => group.Count() > 1) is { } repeated)
        {
            return $"нота {repeated.Key} назначена дважды";
        }

        return null;
    }

    private static string? OtherProblem(SettingsFile file)
    {
        if (!Enum.IsDefined(file.Level))
        {
            return "неизвестный уровень точности";
        }

        if (file.Growth is { IsValid: false })
        {
            return "авторост темпа: шаг 1-20, порог 50-100%, подряд 1-5";
        }

        if (file.Latency?.Values.Any(ms => ms is < CalibrationDesk.MinMs or > CalibrationDesk.MaxMs) is true)
        {
            return $"поправка задержки должна быть от {CalibrationDesk.MinMs} до {CalibrationDesk.MaxMs} мс";
        }

        if (file.Filter is { } filter && (filter.MinVelocity is < 0 or > 127 || filter.RetriggerMs is < 0 or > 1000))
        {
            return "фильтр: сила от 0 до 127, интервал от 0 до 1000 мс";
        }

        if (file.Metronome is { } metronome && !ToMetronome(metronome).IsValid)
        {
            return "метроном: темп 30-240, громкость 0-100, отсчёт 1-4 такта, размер из 1-16 четвертей или восьмых";
        }

        return null;
    }

    private static AppSettings ToSettings(SettingsFile file) => new(
        file.Device,
        ToKit(file.Pads),
        file.Click,
        file.Filter ?? FilterSettings.Default,
        file.Metronome is { } metronome ? ToMetronome(metronome) : MetronomeSettings.Default)
    {
        Level = file.Level,
        Growth = file.Growth ?? TempoGrowth.Default,
        ShowLegend = file.ShowLegend,
        Latency = (file.Latency ?? []).ToImmutableSortedDictionary(),
        Draft = file.Draft is { } draft ? new SetupDraft(ToKit(draft.Pads), ZoneOf(draft)) : null,
    };

    private static Pad ZoneOf(DraftLine draft)
    {
        // В прежних версиях десятой зоной был ход педали, а второго крэша перед райдом не было.
        var step = draft.Step switch { null => 0, > 16 and var ride => ride + 1, > 9 and var cymbal => cymbal - 1, { } drum => drum };
        return draft.At ?? KitSetup.Steps[Math.Clamp(step, 0, KitSetup.Steps.Count - 1)].Pad;
    }

    private static DrumKit ToKit(List<PadLine>? pads) =>
        new((pads ?? []).ToImmutableSortedDictionary(pad => pad.Note, pad => new Pad(pad.Drum, pad.Zone, pad.Opening)));

    private static List<PadLine> ToLines(DrumKit kit) =>
        [.. kit.Pads.Select(entry => new PadLine(entry.Key, entry.Value.Drum, entry.Value.Zone, entry.Value.Opening))];

    private static MetronomeSettings ToMetronome(MetronomeLine line) => new(
        line.Tempo, new TimeSignature(line.Beats, line.Unit), line.Division, line.Accent, line.Volume, line.CountInBars, line.Source, line.AudioOutput);

    private static SettingsFile ToFile(AppSettings settings) => new()
    {
        Device = settings.Device,
        Pads = ToLines(settings.Kit),
        Click = settings.Click,
        Filter = settings.Filter,
        Level = settings.Level,
        Growth = settings.Growth,
        ShowLegend = settings.ShowLegend,
        Latency = new Dictionary<string, int>(settings.Latency),
        Draft = settings.Draft is { } draft ? new DraftLine(ToLines(draft.Kit), draft.At) : null,
        Metronome = new MetronomeLine(
            settings.Metronome.Tempo,
            settings.Metronome.Time.Beats,
            settings.Metronome.Time.Unit,
            settings.Metronome.Division,
            settings.Metronome.Accent,
            settings.Metronome.Volume,
            settings.Metronome.CountInBars,
            settings.Metronome.Source,
            settings.Metronome.AudioOutput),
    };

    private sealed record SettingsFile
    {
        public string? Device { get; init; }

        public List<PadLine>? Pads { get; init; }

        public ModuleNote? Click { get; init; }

        public FilterSettings? Filter { get; init; }

        public MetronomeLine? Metronome { get; init; }

        public HitLevel Level { get; init; } = HitLevel.Beginner;

        public TempoGrowth? Growth { get; init; }

        public bool ShowLegend { get; init; } = true;

        public Dictionary<string, int>? Latency { get; init; }

        public DraftLine? Draft { get; init; }
    }

    /// <param name="Step">Номер зоны из прежних версий, теперь хранится сама зона.</param>
    private sealed record DraftLine(
        List<PadLine>? Pads, Pad? At, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Step = null);

    private sealed record MetronomeLine(
        int Tempo = 80,
        int Beats = 4,
        int Unit = 4,
        ClickDivision Division = ClickDivision.Quarters,
        bool Accent = true,
        int Volume = 80,
        int CountInBars = 1,
        ClickSource Source = ClickSource.Computer,
        string? AudioOutput = null);

    private sealed record PadLine(int Note, Drum Drum, Zone Zone = Zone.Main, Opening Opening = Opening.None);
}
