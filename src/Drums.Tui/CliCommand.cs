namespace Drums.Tui;

public sealed record OpenMenu;

public sealed record ShowLessons;

public sealed record PlayLesson(string Id);

/// <param name="LessonId">Без него - все уроки.</param>
public sealed record ShowHistory(string? LessonId);

public sealed record ShowDevices;

public sealed record WatchMidi(string? Device);

public sealed record SetUpKit(string? Device);

public sealed record OpenMetronome;

public sealed record CalibrateLatency;

public sealed record RecordLesson;

/// <param name="Path">Без него программа спросит.</param>
public sealed record ImportMidi(string? Path);

public sealed record PlayNote(int Note, string? Device);

public sealed record ShowHelp(string? Problem);

public union CliCommand(OpenMenu, ShowLessons, PlayLesson, ShowHistory, ShowDevices, WatchMidi, SetUpKit, OpenMetronome, CalibrateLatency, RecordLesson, ImportMidi, PlayNote, ShowHelp)
{
    public static CliCommand Parse(ReadOnlySpan<string> args) => args switch
    {
        [] => new OpenMenu(),
        ["help" or "--help" or "-h"] => new ShowHelp(null),
        ["lessons"] => new ShowLessons(),
        ["metronome"] => new OpenMetronome(),
        ["latency"] => new CalibrateLatency(),
        ["play", var id] => new PlayLesson(id),
        ["history"] => new ShowHistory(null),
        ["history", var id] => new ShowHistory(id),
        ["record"] => new RecordLesson(),
        ["import"] => new ImportMidi(null),
        ["import", var path] => new ImportMidi(path),
        ["devices"] => new ShowDevices(),
        ["monitor"] => new WatchMidi(null),
        ["monitor", var device] => new WatchMidi(device),
        ["setup"] => new SetUpKit(null),
        ["setup", var device] => new SetUpKit(device),
        ["click", var note, .. { Length: <= 1 } rest] when int.TryParse(note, out var number) && number is >= 0 and <= 127
            => new PlayNote(number, rest is [var device] ? device : null),
        ["click", ..] => new ShowHelp("Для click нужен номер ноты от 0 до 127"),
        _ => new ShowHelp($"Неизвестная команда: {string.Join(" ", args!)}"),
    };
}
