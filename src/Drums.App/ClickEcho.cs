using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Отличает удар от собственного клика, который модуль вернул на вход.</summary>
public sealed record ClickEcho(ModuleNote Note, ImmutableList<TimeSpan> Sent)
{
    private static readonly TimeSpan Early = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan Late = TimeSpan.FromMilliseconds(50);

    public static ClickEcho For(ModuleNote note) => new(note, []);

    public ClickEcho Add(TimeSpan at) => this with { Sent = Sent.Add(at) };

    /// <summary>Один клик гасит не больше одной ноты: второй раз это уже удар.</summary>
    public (ClickEcho Next, bool IsEcho) Check(NoteStruck hit)
    {
        var fresh = Sent.RemoveAll(at => at + Late < hit.At);
        var index = hit.Channel == Note.Channel && hit.Note == Note.Note
            ? fresh.FindIndex(at => at - Early <= hit.At)
            : -1;
        return (this with { Sent = index < 0 ? fresh : fresh.RemoveAt(index) }, index >= 0);
    }
}
