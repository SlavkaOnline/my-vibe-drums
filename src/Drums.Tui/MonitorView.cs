using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Рисует снимок монитора. Состояния не хранит.</summary>
public static class MonitorView
{
    public static IRenderable Render(MidiPort port, MonitorState state)
    {
        var notes = new Table().Title("Ноты").AddColumns("Канал", "Нота", "Удары", "Сила");
        foreach (var n in state.Notes.Values)
        {
            notes.AddRow($"{n.Channel}", $"{n.Note}", $"{n.Hits}", $"{n.MinVelocity}-{n.MaxVelocity}");
        }

        var controls = new Table().Title("Контроллеры").AddColumns("Канал", "Номер", "Сейчас", "Диапазон");
        foreach (var c in state.Controls.Values)
        {
            controls.AddRow($"{c.Channel}", $"{c.Controller}", $"{c.Last}", $"{c.Min}-{c.Max}");
        }

        var status = state.IsConnected ? "[green]подключено[/]" : "[red]отключено[/]";
        return new Rows(
            new Markup($"[bold]{Markup.Escape(port.Name)}[/] {status}   [grey]Esc - выход[/]"),
            new Columns(notes, controls) { Expand = false },
            new Rows(state.Recent.Select(signal => new Text(Describe(signal)))));
    }

    private static string Describe(DrumSignal signal)
    {
        var what = signal switch
        {
            NoteStruck s => $"нота {s.Note}, сила {s.Velocity}, канал {s.Channel}",
            ControlMoved s => $"контроллер {s.Controller} = {s.Value}, канал {s.Channel}",
            PadPressed s => $"нажатие на ноту {s.Note} = {s.Pressure}, канал {s.Channel}",
            OtherMidi s => s.Description,
            DeviceLost => "устройство отключено",
        };
        return $"{signal.At.TotalSeconds,9:F3}  {what}";
    }
}
