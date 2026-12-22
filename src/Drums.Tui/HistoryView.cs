using System.Globalization;
using Drums.App;
using Drums.Core;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

/// <summary>Таблица прошлых тренировок от новых к старым.</summary>
public static class HistoryView
{
    public const int MaxRows = 20;
    private const int BarLength = 10;

    /// <param name="lessons">Нынешние уроки: по ним видно, что ноты с тех пор изменились.</param>
    public static IRenderable Render(IReadOnlyList<PastPractice> practices, IEnumerable<Lesson> lessons, int rows = MaxRows)
    {
        if (practices.Count == 0)
        {
            return new Text("Пока ничего не сыграно");
        }

        var versions = lessons.ToDictionary(lesson => lesson.Id, lesson => lesson.ContentHash());
        var table = new Table().AddColumns("Когда", "Урок", "Темп", "Что", "Удачность", "Ритм");
        foreach (var practice in practices.Take(rows))
        {
            var isOld = versions.TryGetValue(practice.LessonId, out var hash) && hash != practice.ContentHash;
            table.AddRow(
                Date(practice.At),
                Markup.Escape(practice.Title) + (isOld ? " [grey](прежние ноты)[/]" : ""),
                Tempo(practice),
                What(practice),
                Percent(practice.SuccessPercent),
                practice.RhythmPercent is { } rhythm ? $"{rhythm:F0}%" : "-");
        }

        return practices.Count > rows ? new Rows(table, new Text($"Показаны последние {rows} из {practices.Count}")) : table;
    }

    public static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("dd.MM.yy HH:mm", CultureInfo.InvariantCulture);

    public static string Tempo(PastPractice practice) =>
        practice.MinTempo == practice.MaxTempo ? $"{practice.MinTempo}" : $"{practice.MinTempo}-{practice.MaxTempo}";

    /// <summary>Короткий результат для списка уроков.</summary>
    public static string Result(PastPractice practice) => $"{practice.SuccessPercent ?? 0:F0}%, темп {Tempo(practice)}";

    private static string What(PastPractice practice)
    {
        var what = practice switch
        {
            { Kind: PracticeKind.Wait } => $"разбор нот, неверных ударов {practice.Extras}",
            { Kind: PracticeKind.Whole } => "весь урок",
            { FromBar: var from, ToBar: var to } when from == to => $"такт {from}, проходов {practice.Passes}",
            _ => $"такты {practice.FromBar}-{practice.ToBar}, проходов {practice.Passes}",
        };
        return practice.IsComplete || practice.Kind is PracticeKind.Loop ? what : $"{what}, не до конца";
    }

    private static string Percent(double? success)
    {
        if (success is not { } percent)
        {
            return "-";
        }

        var filled = (int)Math.Round(percent / 100 * BarLength);
        return $"[green]{new string('█', filled)}[/][grey]{new string('░', BarLength - filled)}[/] {percent:F0}%";
    }
}
