using Drums.App;
using Drums.Core;

namespace Drums.Tui;

/// <summary>Рисует снимок урока: заголовок, ноты, итог и подсказки. Состояния не хранит.</summary>
public sealed class PracticeView(Lesson lesson, ScoreGlyphs glyphs)
{
    private const int HeaderRows = 2;
    private const int FooterRows = 3;
    private readonly ScoreView _score = new(ScoreLayout.Of(lesson), glyphs);

    public CellCanvas Render(PracticeState state, int width, int height)
    {
        var canvas = new CellCanvas(width, height);
        var needWidth = Math.Max(_score.MinWidth(state.ShowLegend), 76);
        const int needHeight = HeaderRows + ScoreView.SystemHeight + FooterRows;
        if (width < needWidth || height < needHeight)
        {
            canvas.Write(0, 0, $"Нужно окно {needWidth}x{needHeight},", Tone.Warning);
            canvas.Write(0, 1, $"сейчас {width}x{height}. Увеличьте его", Tone.Warning);
            canvas.Write(0, 2, "или уменьшите шрифт.", Tone.Warning);
            return canvas;
        }

        canvas.Write(0, 1, $"темп {state.Tempo} ({100.0 * state.Tempo / lesson.Tempo:F0}%)  уровень: {Level(state.Level)}  тактов отсчёта: {state.CountInBars}");
        var (stage, tone) = Stage(state);
        canvas.Write(0, 0, lesson.Title, Tone.Strong);
        canvas.Write(width - stage.Length - 1, 0, $" {stage}", tone);

        var cursor = state.Run is { } run ? Math.Max(run.Tick, run.StartTick) : 0;
        _score.Draw(canvas, HeaderRows, height - HeaderRows - FooterRows, state.ShowLegend, state.Run?.Score, cursor);

        var (note, noteTone) = Footer(state);
        // Длинное сообщение временно занимает и строку обозначений.
        canvas.Write(0, height - 2, Signs(), Tone.Dim);
        foreach (var (row, line) in Wrap(note, width).Take(2).Index())
        {
            canvas.Write(0, height - FooterRows + row, line.PadRight(width), noteTone);
        }

        canvas.Write(0, height - 1, Hints(state), Tone.Dim);
        return canvas;
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        while (text.Length > width)
        {
            var space = text.LastIndexOf(' ', width);
            var end = space > 0 ? space : width;
            yield return text[..end];
            text = text[end..].TrimStart();
        }

        yield return text;
    }

    private (string Text, Tone Tone) Stage(PracticeState state) => state.Run?.Stage switch
    {
        null => ("готов", Tone.Dim),
        CountingIn => ($"отсчёт: {BeatsLeft(state.Run!)}", Tone.Warning),
        PlayingLesson => ($"такт {Math.Min(lesson.Bars.Count, (int)(state.Run!.Tick / lesson.Time.BarTicks) + 1)} из {lesson.Bars.Count}", Tone.Good),
        Paused paused => (paused.Problem is null ? "пауза" : "остановлено", Tone.Warning),
        Finished finished => (finished.Complete ? "сыграно" : "остановлено раньше конца", Tone.Strong),
    };

    private int BeatsLeft(PracticeSnapshot run) =>
        Math.Max(1, (int)Math.Ceiling((run.StartTick - run.Tick) * lesson.Time.Unit / Lesson.TicksPerWhole));

    private static (string Text, Tone Tone) Footer(PracticeState state)
    {
        if ((state.Problem ?? (state.Run?.Stage is Paused paused ? paused.Problem : null)) is { } problem)
        {
            return (problem, Tone.Bad);
        }

        if (state.Run is not { } run)
        {
            return state.NotSetUp.IsEmpty
                ? ("", Tone.Normal)
                : ($"Не настроены: {string.Join(", ", state.NotSetUp.Select(DrumNames.Short))}. Эти ноты будут считаться пропущенными.", Tone.Warning);
        }

        return run.Stage is Finished ? (Summary(ScoreSummary.Of(run.Score)), Tone.Strong) : (LastMistake(run.Score), Tone.Bad);
    }

    private static string Summary(ScoreSummary summary)
    {
        if (summary.SuccessPercent is not { } success)
        {
            return "Ничего не сыграно";
        }

        var mean = summary.MeanDelta.TotalMilliseconds;
        var habit = summary.Hits == 0 ? "" : mean switch
        {
            < -10 => $", спешите на {-mean:F0} мс",
            > 10 => $", отстаёте на {mean:F0} мс",
            _ => ", ровно по клику",
        };
        return $"Удачность {success:F0}%, точность ритма {summary.RhythmPercent ?? 0:F0}%{habit}. Нот {summary.Hits} из {summary.Notes}, лишних {summary.Extras}";
    }

    /// <summary>Последняя ошибка словами: по одному красному знаку не понять, что случилось.</summary>
    private static string LastMistake(Score score)
    {
        var note = score.Notes.FindLast(note => note.Result is not (Pending or NoteHit));
        var extra = score.Extras.IsEmpty ? null : score.Extras[^1];
        if (extra is not null && (note is null || extra.At > note.At))
        {
            return $"Лишний удар: {Name(extra.Pad)}";
        }

        if (note is null)
        {
            return "";
        }

        var expected = DrumNames.Short(note.Note.Pad.Drum);
        return note.Result switch
        {
            Missed => $"Пропуск: {expected}",
            WrongDrum wrong => $"Не тот барабан: нужен {expected}, сыгран {Name(wrong.Played)}",
            WrongZone => $"Не та зона: {expected}",
            WrongOpening wrong => wrong.Played.Opening is Opening.Open ? "Хай-хэт должен быть закрыт" : "Хай-хэт должен быть открыт",
            _ => "",
        };
    }

    private static string Name(Recognition pad) => pad switch
    {
        KnownPad known => DrumNames.Short(known.Pad.Drum),
        UnknownNote unknown => $"нота {unknown.Note}, она не настроена",
    };

    private string Signs() =>
        $"{glyphs.Perfect} точно  {glyphs.Early} рано  {glyphs.Late} поздно  {glyphs.Wrong} ошибка  {glyphs.Extra} лишний  {glyphs.Open} открытый хай-хэт";

    private static string Hints(PracticeState state) => state.Run?.Stage switch
    {
        CountingIn or PlayingLesson => "пробел - пауза, Tab - подписи, Esc - закончить",
        Paused => "пробел - продолжить, Tab - подписи, Esc - закончить",
        Finished => "пробел - ещё раз, ←→ темп, ↑↓ уровень, 1-4 отсчёт, Tab подписи, Esc - выйти",
        null => "пробел - начать, ←→ темп, ↑↓ уровень, 1-4 отсчёт, Tab подписи, Esc - выйти",
    };

    private static string Level(HitLevel level) => level switch
    {
        HitLevel.Medium => "средний",
        HitLevel.Strict => "строгий",
        _ => "новичок",
    };
}
