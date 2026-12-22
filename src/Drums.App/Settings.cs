using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <param name="Device">Имя устройства: идентификатор может смениться при подключении к другому порту.</param>
/// <param name="Click">Нота, которой модуль играет клик. Нет, пока не проверена на слух.</param>
public sealed record AppSettings(string? Device, DrumKit Kit, ModuleNote? Click, FilterSettings Filter, MetronomeSettings Metronome)
{
    public static AppSettings Default { get; } = new(null, DrumKit.Empty, null, FilterSettings.Default, MetronomeSettings.Default);

    public HitLevel Level { get; init; } = HitLevel.Beginner;

    public TempoGrowth Growth { get; init; } = TempoGrowth.Default;

    /// <summary>Подписывать барабаны слева от нот.</summary>
    public bool ShowLegend { get; init; } = true;

    /// <summary>Поправка на задержку в миллисекундах для каждого выхода клика.</summary>
    public ImmutableSortedDictionary<string, int> Latency { get; init; } = ImmutableSortedDictionary<string, int>.Empty;

    /// <summary>Незаконченная настройка установки. Для игры не используется.</summary>
    public SetupDraft? Draft { get; init; }

    public int LatencyMs(string? output) => output is null ? 0 : Latency.GetValueOrDefault(output);
}

public sealed record SettingsLoaded(AppSettings Settings);

public sealed record SettingsMissing;

public sealed record SettingsBroken(string Path, string Reason);

public union SettingsResult(SettingsLoaded, SettingsMissing, SettingsBroken);

public interface ISettingsStore
{
    SettingsResult Load();

    void Save(AppSettings settings);
}
