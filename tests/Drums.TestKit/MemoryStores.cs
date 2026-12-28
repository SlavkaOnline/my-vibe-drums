using System.Collections.Immutable;
using Drums.App;
using Drums.Core;

namespace Drums.TestKit;

/// <summary>Настройки в памяти.</summary>
public sealed class MemorySettings(SettingsResult current) : ISettingsStore
{
    public SettingsResult Current { get; set; } = current;

    public SettingsResult Load() => Current;

    public void Save(AppSettings settings) => Current = new SettingsLoaded(settings);
}

/// <summary>Папка уроков в памяти.</summary>
public sealed class MemoryLessons(params LessonEntry[] entries) : ILessonLibrary
{
    public ImmutableList<LessonEntry> Entries { get; set; } = [.. entries];

    public ImmutableList<LessonEntry> Load() => Entries;

    public LessonSaving Save(Lesson lesson, bool replace) => new LessonNotSaved("Папка только для чтения");
}
