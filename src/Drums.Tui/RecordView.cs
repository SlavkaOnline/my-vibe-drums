using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Рисует снимок экрана записи. Состояния не хранит.</summary>
public static class RecordView
{
    public static IRenderable Render(RecordState state)
    {
        var rows = Enum.GetValues<RecordRow>().Select(row => new Markup(Row(state, row)));
        return new Rows(
        [
            new Markup("[bold]Записать свой урок[/]"),
            new Text("Сыграйте рисунок под клик, приложение запишет его нотами."),
            new Text(""),
            .. rows,
            new Text(""),
            new Markup(state.Run is { } run ? Progress(run) : state.Problem is { } problem ? $"[red]{Markup.Escape(problem)}[/]" : ""),
            new Markup(state.Run is null
                ? "[grey]пробел - записать, вверх и вниз - строка, влево и вправо - изменить, Esc - выйти[/]"
                : "[grey]пробел или Esc - прервать[/]"),
        ]);
    }

    private static string Row(RecordState state, RecordRow row)
    {
        var plan = state.Plan;
        var (title, value) = row switch
        {
            RecordRow.Tempo => ("Темп", $"{plan.Tempo}"),
            RecordRow.Time => ("Размер", $"{plan.Time.Beats}/{plan.Time.Unit}"),
            RecordRow.Bars => ("Сколько тактов", $"{plan.Bars}"),
            _ => ("Тактов отсчёта", $"{plan.CountInBars}"),
        };
        var line = $"{title,-22}{value}";
        return row == state.Selected ? $"[bold yellow]> {line}[/]" : $"  {line}";
    }

    private static string Progress(RecordingSnapshot run)
    {
        var time = run.Plan.Time;
        var beat = (int)Math.Floor(run.Tick * time.Unit / Lesson.TicksPerWhole);
        var inBar = ((beat % time.Beats) + time.Beats) % time.Beats;
        var beats = string.Join(' ', Enumerable.Range(0, time.Beats).Select(index => index == inBar ? "[bold green]●[/]" : "[grey]○[/]"));
        return run.Stage is CountingIn
            ? $"[yellow]отсчёт[/]  {beats}"
            : $"[bold red]запись[/]  {beats}  такт {Math.Clamp((beat / time.Beats) + 1, 1, run.Plan.Bars)} из {run.Plan.Bars}  ударов: {run.Notes.Count}";
    }
}
