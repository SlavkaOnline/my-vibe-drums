using Drums.Core;

namespace Drums.App;

/// <param name="Device">Имя устройства: идентификатор может смениться при подключении к другому порту.</param>
/// <param name="Click">Нота, которой модуль играет клик. Нет, пока не проверена на слух.</param>
public sealed record AppSettings(string? Device, DrumKit Kit, ModuleNote? Click, FilterSettings Filter, MetronomeSettings Metronome)
{
    public static AppSettings Default { get; } = new(null, DrumKit.Empty, null, FilterSettings.Default, MetronomeSettings.Default);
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
