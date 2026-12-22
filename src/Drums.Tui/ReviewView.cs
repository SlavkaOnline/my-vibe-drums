using Drums.App;
using Drums.Core;

namespace Drums.Tui;

/// <summary>Рисует урок перед сохранением: ноты или список настроек с потерями.</summary>
public sealed class ReviewView(ScoreGlyphs glyphs)
{
    private const int HeaderRows = 2;
    private const int FooterRows = 3;
    private const int TitleWidth = 30;

    // Разметка нот пересчитывается, только когда меняется сам урок.
    private (Lesson Lesson, ScoreView View)? _score;

    public CellCanvas Render(ReviewState state, int width, int height)
    {
        var canvas = new CellCanvas(width, height);
        var lesson = state.Lesson;
        canvas.Write(0, 0, state.Draft.Take.IsRecorded ? "Новый урок с установки" : "Новый урок из файла", Tone.Strong);
        var about = $"темп {lesson.Tempo}, {lesson.Time.Beats}/{lesson.Time.Unit}, тактов {lesson.Bars.Count}";
        canvas.Write(width - about.Length, 0, about, Tone.Dim);

        if (state.Stage is AskReplace ask)
        {
            canvas.Write(0, 2, $"{Path.GetFileName(ask.Path)} уже есть.", Tone.Warning);
            canvas.Write(0, 4, $"Enter - сохранить как «{ask.FreeTitle}»");
            canvas.Write(0, 5, "Tab   - заменить прежний урок этим");
            canvas.Write(0, 6, "Esc   - вернуться");
            return canvas;
        }

        if (state.ShowsNotes)
        {
            DrawNotes(canvas, state);
        }
        else
        {
            DrawList(canvas, state);
        }

        canvas.Write(0, height - 1, $"↑↓ строка, {(state.Selected.Field is ReviewField.Title ? "печатайте название" : "←→ изменить")}, "
            + $"Tab - {(state.ShowsNotes ? "список" : "ноты")}, Enter - сохранить, Esc - {(state.Draft.Take.IsRecorded ? "заново" : "выйти")}", Tone.Dim);
        return canvas;
    }

    private void DrawNotes(CellCanvas canvas, ReviewState state)
    {
        var lesson = state.Lesson;
        var (title, value) = Row(state, state.Selected);
        canvas.Write(0, 1, $"> {title}: {value}", Tone.Warning);
        if (!ReferenceEquals(_score?.Lesson, lesson))
        {
            _score = (lesson, new ScoreView(ScoreLayout.Of(lesson), glyphs));
        }

        _score.Value.View.Draw(
            canvas, HeaderRows, canvas.Height - HeaderRows - FooterRows, legend: true, score: null,
            state.FirstBar * lesson.Time.BarTicks, 0, lesson.Bars.Count, isLoop: false);

        var lines = Notices(state, canvas.Width);
        const int room = FooterRows - 1;
        foreach (var (row, (text, tone)) in lines.Take(room).Index())
        {
            canvas.Write(0, canvas.Height - FooterRows + row, row == room - 1 && lines.Count > room ? "есть ещё потери, Tab - весь список" : text, tone);
        }
    }

    private static void DrawList(CellCanvas canvas, ReviewState state)
    {
        var notices = Notices(state, canvas.Width);
        var room = Math.Max(3, canvas.Height - HeaderRows - notices.Count - 2);
        var selected = state.Rows.IndexOf(state.Selected);
        var first = Math.Clamp(selected - (room / 2), 0, Math.Max(0, state.Rows.Count - room));
        var shown = state.Rows.Skip(first).Take(room).ToList();
        foreach (var (line, row) in shown.Index())
        {
            var (title, value) = Row(state, row);
            var isSelected = row == state.Selected;
            canvas.Write(0, HeaderRows + line, $"{(isSelected ? '>' : ' ')} {title,-TitleWidth}{value}", isSelected ? Tone.Warning : Tone.Normal);
        }

        foreach (var (line, (text, tone)) in notices.Index())
        {
            canvas.Write(0, HeaderRows + shown.Count + 1 + line, text, tone);
        }
    }

    private static (string Title, string Value) Row(ReviewState state, ReviewRow row)
    {
        var draft = state.Draft;
        return row switch
        {
            { Field: ReviewField.Title } => ("Название", draft.Title + (state.Selected.Field is ReviewField.Title ? "_" : "")),
            { Field: ReviewField.Part } => ("Дорожка", $"{draft.Take.Parts[draft.Part].Name} ({draft.Part + 1} из {draft.Take.Parts.Count})"),
            { Field: ReviewField.Grid } => ("Сетка", GridName(draft.Grid)),
            { Field: ReviewField.Zones } => ("Различать обод и край", draft.KeepsZones ? "да" : "нет"),
            { Field: ReviewField.FirstBar } => ("Показать с такта", $"{state.FirstBar + 1}"),
            _ => ($"Нота {row.Note}", draft.Map.Recognize(row.Note!.Value) is KnownPad known ? DrumNames.Full(known.Pad) : "пропустить"),
        };
    }

    private static List<(string Text, Tone Tone)> Notices(ReviewState state, int width)
    {
        if (state.Problem is { } problem)
        {
            return [.. PracticeView.Wrap(problem, width).Select(line => (line, Tone.Bad))];
        }

        if (state.Losses.IsEmpty)
        {
            return state.Draft.Take.IsRecorded ? [] : [("Всё перенесено без потерь", Tone.Good)];
        }

        var text = string.Join("; ", state.Losses.Select(Describe));
        return [.. PracticeView.Wrap($"Изменится: {text}", width).Select(line => (line, Tone.Warning))];
    }

    private static string Describe(DraftLoss loss) => loss switch
    {
        SkippedNote skipped => $"пропущена нота {skipped.Note}, ударов: {skipped.Hits}",
        MovedHits moved => $"сдвинуто к сетке ударов: {moved.Count}",
        MergedHits merged => $"слилось ударов: {merged.Count}, поможет сетка мельче",
        HitsAfterEnd after => $"ударов после конца записи: {after.Count}",
        BarsCut cut => $"взяты только первые такты: {cut.Kept}",
        TempoChanges => "темп в файле меняется, взят начальный",
        TempoLimited limited => $"темп {limited.From:F0} заменён на {limited.To}",
        TimeChanges changes => $"размер в файле меняется, взят начальный {changes.Used.Beats}/{changes.Used.Unit}",
        StrengthLost => "разная сила ударов не переносится",
    };

    private static string GridName(Grid? grid) => grid switch
    {
        Grid.Eighths => "восьмые",
        Grid.EighthTriplets => "триоли",
        Grid.Sixteenths => "шестнадцатые",
        Grid.SixteenthTriplets => "триоли шестнадцатых",
        _ => "подобрать для каждого такта",
    };
}
