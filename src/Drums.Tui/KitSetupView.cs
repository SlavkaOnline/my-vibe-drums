using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Рисует снимок настройки. Состояния не хранит.</summary>
public static class KitSetupView
{
    public static IRenderable Render(MidiPort port, KitSetup setup)
    {
        var status = setup.IsConnected ? "[green]подключено[/]" : "[red]отключено, подтверждённое можно сохранить[/]";
        return new Rows(
            new Markup($"[bold]Настройка установки[/]  {Markup.Escape(port.Name)} {status}"),
            Zones(setup),
            new Text(""),
            new Rows(Stage(setup).Select(line => new Markup(line))));
    }

    private static Table Zones(KitSetup setup)
    {
        var groups = KitSetup.Steps.Index().GroupBy(step => Group(step.Item)).ToList();
        var left = Column(setup, groups.Take(1));
        var right = Column(setup, groups.Skip(1));
        var table = new Table().NoBorder().HideHeaders().AddColumns("", "");
        for (var row = 0; row < Math.Max(left.Count, right.Count); row++)
        {
            table.AddRow(left.ElementAtOrDefault(row) ?? "", right.ElementAtOrDefault(row) ?? "");
        }

        return table;
    }

    private static List<string> Column(KitSetup setup, IEnumerable<IGrouping<string, (int Index, SetupStep Item)>> groups)
    {
        var shown = groups.ToList();
        var width = shown.SelectMany(group => group).Max(step => step.Item.Title.Length) + 2;
        return [.. shown.SelectMany(group => group.Select(step => Zone(setup, step.Index, width)).Prepend($"[bold blue]{group.Key}[/]"))];
    }

    private static string Group(SetupStep step) => step switch
    {
        AssignPad { Pad.Drum: Drum.Crash } => "Крэш",
        AssignPad { Pad.Drum: Drum.Ride } => "Райд",
        AssignPad { Pad.Drum: Drum.HiHat or Drum.HiHatPedal } or MeasurePedal => "Хай-хэт",
        AssignPad => "Барабаны",
    };

    private static string Zone(KitSetup setup, int index, int width)
    {
        var step = KitSetup.Steps[index];
        var value = step switch
        {
            AssignPad assign => Notes(setup.Kit, assign.Pad),
            MeasurePedal => setup.Kit.Pedal is { } pedal ? $"[green]{pedal.Closed}-{pedal.Open}[/]" : "[grey]-[/]",
        };
        var title = step.Title.PadRight(width);
        return index == setup.Selected ? $"[bold yellow]> {title}[/]{value}" : $"  {title}{value}";
    }

    private static string Notes(DrumKit kit, Pad pad)
    {
        var notes = kit.NotesOf(pad);
        if (notes.IsEmpty)
        {
            return "[grey]-[/]";
        }

        var byPedal = pad.Opening is not Opening.None && notes.Any(note => kit.Pads[note].Opening is Opening.None);
        return $"[green]{string.Join(", ", notes)}[/]{(byPedal ? " [grey]по педали[/]" : "")}";
    }

    private static ImmutableList<string> Stage(KitSetup setup) => setup.Stage switch
    {
        Listening =>
        [
            $"[bold]{setup.Step.Title}[/]: {setup.Step.Hint}",
            .. Assigned(setup),
            .. Reading(setup),
            "[grey]Enter - верно, пробел - переиграть, 0 - такой зоны нет[/]",
            "[grey]Backspace или стрелка вверх - назад, стрелка вниз - вперёд, Esc - к проверке[/]",
        ],
        ConfirmReplace replace =>
        [
            $"[yellow]Нота {string.Join(", ", replace.Notes)} уже назначена: {Title(replace.Owner)}[/]",
            "Возможно, удар пришёлся не туда или модуль не различает эти зоны.",
            $"[grey]Enter - отдать зоне «{setup.Step.Title}», пробел - переиграть, Backspace - назад[/]",
        ],
        Reviewing =>
        [
            "[bold]Проверка[/]: бейте по любым зонам и сверяйте с тем, что распознано",
            Recognized(setup.LastHit),
            $"[grey]отсеяно фильтром: {setup.Filtered}[/]",
            "[grey]стрелки вверх и вниз - выбрать зону, Enter - настроить её заново[/]",
            "[grey]0 - очистить зону, Esc - закончить[/]",
        ],
        AskSave =>
        [
            "[bold]Сохранить настройку?[/]",
            "[grey]Enter - сохранить, 0 - выйти без сохранения, Esc - вернуться[/]",
        ],
        AskResume ask =>
        [
            $"[bold]Осталась незаконченная настройка[/], вы остановились на зоне «{KitSetup.Steps[Math.Clamp(ask.Draft.Step, 0, KitSetup.Steps.Count - 1)].Title}»",
            "[grey]Enter - продолжить, 0 - начать заново, Esc - выйти[/]",
        ],
        SetupClosed closed => [closed.Save ? "[green]Настройка сохранена[/]" : "Настройка не изменена"],
    };

    /// <summary>При возврате к зоне видно, что ей уже назначено и что это можно заменить.</summary>
    private static ImmutableList<string> Assigned(KitSetup setup)
    {
        var current = setup.Step switch
        {
            AssignPad assign when !setup.Kit.NotesOf(assign.Pad).IsEmpty => $"нота {string.Join(", ", setup.Kit.NotesOf(assign.Pad))}",
            MeasurePedal when setup.Kit.Pedal is { } pedal => $"закрыт = {pedal.Closed}, открыт = {pedal.Open}",
            AssignPad or MeasurePedal => null,
        };
        return current is null ? [] : [$"Сейчас назначено: [green]{current}[/]. Чтобы заменить, сыграйте заново и нажмите Enter"];
    }

    private static ImmutableList<string> Reading(KitSetup setup) => setup.Reading switch
    {
        Silence => ["[grey]пока тихо[/]"],
        HeardNotes { Notes: [var only] } => [$"Слышу: [bold]{Describe(only)}[/]"],
        HeardNotes heard =>
        [
            $"Слышу несколько: [bold]{string.Join("; ", heard.Notes.Select(Describe))}[/]",
            $"[yellow]Enter возьмёт только ноту {heard.Notes[0].Note}, Tab возьмёт все. Если задели соседний пэд, переиграйте.[/]",
        ],
        HeardPedal pedal =>
        [
            $"Слышу: [bold]контроллер {pedal.Range.Controller}, сейчас {pedal.Now}[/]",
            $"закрыт = {pedal.Range.Closed}, открыт = {pedal.Range.Open}",
        ],
    };

    private static string Describe(NoteSummary note) =>
        $"нота {note.Note}, ударов {note.Hits}, сила {note.MinVelocity}-{note.MaxVelocity}";

    private static string Recognized(Recognition? hit) => hit switch
    {
        null => "[grey]распознано: пока ничего[/]",
        KnownPad known => $"распознано: [bold green]{Title(known.Pad)}[/]",
        UnknownNote unknown => $"[red]нота {unknown.Note} никому не назначена[/]",
    };

    private static string Title(Pad pad)
    {
        var titles = KitSetup.Steps.Select(step => step is AssignPad assign ? assign : null).OfType<AssignPad>().ToList();
        return titles.Find(step => step.Pad == pad)?.Title
            ?? $"{titles.First(step => step.Pad.Drum == pad.Drum && step.Pad.Zone == pad.Zone).Title} (открытие по педали)";
    }
}
