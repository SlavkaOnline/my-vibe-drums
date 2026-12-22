using Drums.Core;

namespace Drums.App;

/// <summary>Computer - звук через выбранный выход, в том числе по USB в модуль. Module - MIDI-нота, её озвучивает сам модуль.</summary>
public enum ClickSource { Computer, Module }

/// <param name="Volume">От 0 до 100.</param>
/// <param name="CountInBars">Тактов отсчёта перед уроком.</param>
/// <param name="AudioOutput">Имя звукового выхода. Если не выбран, берётся выход установки, а без неё системный.</param>
public sealed record MetronomeSettings(
    int Tempo,
    TimeSignature Time,
    ClickDivision Division,
    bool Accent,
    int Volume,
    int CountInBars,
    ClickSource Source,
    string? AudioOutput)
{
    public static MetronomeSettings Default { get; } =
        new(80, new TimeSignature(4, 4), ClickDivision.Quarters, true, 80, 1, ClickSource.Computer, null);

    public bool IsValid =>
        Tempo is >= Lesson.MinTempo and <= Lesson.MaxTempo
        && Volume is >= 0 and <= 100
        && CountInBars is >= 1 and <= 4
        && Time is { Beats: >= 1 and <= 16, Unit: 4 or 8 }
        && Enum.IsDefined(Division)
        && Enum.IsDefined(Source);
}
