using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Рисует снимок метронома. Состояния не хранит.</summary>
public static class MetronomeView
{
    public static IRenderable Render(MetronomeState state)
    {
        var rows = Enum.GetValues<MetronomeRow>().Select(row => new Markup(Row(state, row)));
        return new Rows([new Markup($"[bold]Метроном[/]  {Beats(state)}"), .. rows, new Text(""), .. Hints(state).Select(line => new Markup(line))]);
    }

    private static string Beats(MetronomeState state)
    {
        if (state.Position is not { } position)
        {
            return "[grey]стоит[/]";
        }

        var beats = Enumerable.Range(1, state.Settings.Time.Beats).Select(beat => beat == position.Beat ? "[bold green]●[/]" : "[grey]○[/]");
        return $"{string.Join(' ', beats)}  такт {position.Bar}";
    }

    private static string Row(MetronomeState state, MetronomeRow row)
    {
        var settings = state.Settings;
        var (title, value) = row switch
        {
            MetronomeRow.Tempo => ("Темп", $"{settings.Tempo}"),
            MetronomeRow.Time => ("Размер", $"{settings.Time.Beats}/{settings.Time.Unit}"),
            MetronomeRow.Division => ("Клик", Division(settings)),
            MetronomeRow.Accent => ("Акцент первой доли", settings.Accent ? "да" : "нет"),
            MetronomeRow.Volume => ("Громкость", $"{settings.Volume}%"),
            MetronomeRow.CountIn => ("Отсчёт перед уроком", $"тактов: {settings.CountInBars}"),
            MetronomeRow.Sound => ("Где звучит", Markup.Escape(state.Sound)),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
        var line = $"{title,-22}{value}";
        return row == state.Selected ? $"[bold yellow]> {line}[/]" : $"  {line}";
    }

    private static string Division(MetronomeSettings settings) => settings switch
    {
        { Division: ClickDivision.Sixteenths } => "шестнадцатые",
        { Time.Unit: 8 } or { Division: ClickDivision.Eighths } => "восьмые",
        { Division: ClickDivision.Triplets } => "триоли",
        _ => "четверти",
    };

    private static string[] Hints(MetronomeState state) => state.Stage switch
    {
        TryingModule trying =>
        [
            $"[bold]Модуль сыграл ноту {trying.Note.Note}. Слышно?[/]",
            "[grey]Enter - да, пробел - ещё раз, стрелки - другая нота, 0 - не слышно, оставить звук компьютера[/]",
        ],
        Adjusting =>
        [
            state.Problem is { } problem ? $"[red]{Markup.Escape(problem)}[/]" : "",
            "[grey]пробел - старт и стоп, вверх и вниз - строка, влево и вправо - изменить, Esc - выйти[/]",
        ],
    };
}
