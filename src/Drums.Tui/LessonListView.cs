using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

public static class LessonListView
{
    public static IRenderable Render(ImmutableList<LessonEntry> entries)
    {
        var table = new Table().AddColumns("Урок", "Темп", "Размер", "Тактов", "Откуда", "Результат", "id");
        foreach (var lesson in entries.Select(entry => entry is ReadyLesson ready ? ready.Lesson : null).OfType<Lesson>())
        {
            table.AddRow(
                Markup.Escape(lesson.Title),
                $"{lesson.Tempo}",
                $"{lesson.Time.Beats}/{lesson.Time.Unit}",
                $"{lesson.Bars.Count}",
                Origin(lesson.Origin),
                "[grey]не сыгран[/]",
                Markup.Escape(lesson.Id));
        }

        return Problems(entries) is { } problems ? new Rows(table, problems) : table;
    }

    /// <summary>Почему часть файлов не загрузилась. Нет, если загрузились все.</summary>
    public static IRenderable? Problems(ImmutableList<LessonEntry> entries)
    {
        var lines = entries
            .Select(entry => entry is BrokenLesson broken ? broken : null)
            .OfType<BrokenLesson>()
            .SelectMany(broken => broken.Errors.Select(error =>
                new Text($"{Path.GetFileName(broken.Path)}, строка {error.Line}: {error.Reason}", new Style(Color.Red))))
            .ToList();
        return lines.Count == 0 ? null : new Rows([new Text("Не удалось загрузить:"), .. lines]);
    }

    /// <summary>Урок одной строкой в списке выбора.</summary>
    public static string Line(Lesson lesson) =>
        Markup.Escape($"{lesson.Title,-36} темп {lesson.Tempo,3}  {lesson.Time.Beats}/{lesson.Time.Unit}  тактов {lesson.Bars.Count}");

    private static string Origin(LessonOrigin origin) => origin switch
    {
        Own => "свой",
        Starter => "стартовый",
        Generated => "упражнение",
    };
}
