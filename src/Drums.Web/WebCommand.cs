using System.Text.Json;

namespace Drums.Web;

public sealed record OpenLesson(string Id);

public sealed record CloseLesson;

public sealed record StartLesson;

public sealed record PauseLesson;

public sealed record ResumeLesson;

public sealed record StopLesson;

public sealed record SetTempo(int Tempo);

public sealed record RepeatWorstBar;

public sealed record PlayWholeLesson;

public sealed record CloseOutcome;

/// <summary>
/// Просьба со страницы. Называет цель, а не клавишу: вторая «пауза» с другого устройства не должна снять первую.
/// </summary>
public union WebCommand(OpenLesson, CloseLesson, StartLesson, PauseLesson, ResumeLesson, StopLesson, SetTempo, RepeatWorstBar, PlayWholeLesson, CloseOutcome)
{
    /// <summary>Нет, если такой команды нет или в ней не хватает данных.</summary>
    public static WebCommand? Parse(JsonElement message) => Text(message, "kind") switch
    {
        "open" when Text(message, "id") is { } id => new OpenLesson(id),
        "close" => new CloseLesson(),
        "start" => new StartLesson(),
        "pause" => new PauseLesson(),
        "resume" => new ResumeLesson(),
        "stop" => new StopLesson(),
        "tempo" when message.TryGetProperty("tempo", out var tempo) && tempo.ValueKind is JsonValueKind.Number && tempo.TryGetInt32(out var value) => new SetTempo(value),
        "repeatWorst" => new RepeatWorstBar(),
        "whole" => new PlayWholeLesson(),
        "closeOutcome" => new CloseOutcome(),
        _ => null,
    };

    internal static string? Text(JsonElement message, string name) =>
        message.ValueKind is JsonValueKind.Object && message.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;
}
