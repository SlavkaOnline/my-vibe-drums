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
        var table = new Table().AddColumns("Урок", "Темп", "Размер", "Тактов", "Откуда", "Результат");
        var problems = new List<IRenderable>();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case ReadyLesson { Lesson: var lesson }:
                    table.AddRow(
                        Markup.Escape(lesson.Title),
                        $"{lesson.Tempo}",
                        $"{lesson.Time.Beats}/{lesson.Time.Unit}",
                        $"{lesson.Bars.Count}",
                        Origin(lesson.Origin),
                        "[grey]не сыгран[/]");
                    break;
                case BrokenLesson broken:
                    problems.AddRange(broken.Errors.Select(error =>
                        new Text($"{Path.GetFileName(broken.Path)}, строка {error.Line}: {error.Reason}", new Style(Color.Red))));
                    break;
            }
        }

        return problems.Count == 0 ? table : new Rows([table, new Text("Не удалось загрузить:"), .. problems]);
    }

    private static string Origin(LessonOrigin origin) => origin switch
    {
        Own => "свой",
        Starter => "стартовый",
        Generated => "упражнение",
    };
}
