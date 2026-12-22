using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Рисует снимок калибровки. Состояния не хранит.</summary>
public static class CalibrationView
{
    public static IRenderable Render(CalibrationState state) => new Rows(
        new Markup($"[bold]Калибровка задержки[/]  {Markup.Escape(state.Output ?? "нет звука")}"),
        new Markup($"Поправка: [bold yellow]{state.LatencyMs} мс[/]"),
        new Text(""),
        new Markup(state.Problem is { } problem ? $"[red]{Markup.Escape(problem)}[/]" : Status(state)),
        new Text(""),
        new Markup("[grey]пробел - старт и стоп, влево и вправо - изменить вручную, Esc - сохранить и выйти[/]"));

    private static string Status(CalibrationState state) => state.Result switch
    {
        null => "Нажмите пробел и бейте по одному пэду ровно вместе с кликом.",
        NeedMoreHits need => $"Бейте вместе с кликом. Осталось ударов: [bold]{need.Left}[/]",
        LatencyFound found => $"Измерено: [bold green]{found.Latency.TotalMilliseconds:F0} мс[/], разброс {found.Spread.TotalMilliseconds:F0} мс. Enter - применить",
        TooUneven uneven => $"[yellow]Удары неровные, разброс {uneven.Spread.TotalMilliseconds:F0} мс. Нажмите пробел и попробуйте ещё раз.[/]",
    };
}
