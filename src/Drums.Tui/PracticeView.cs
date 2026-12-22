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

        var plan = state.Plan;
        canvas.Write(0, 1, Header(state));
        var (stage, tone) = Stage(state);
        canvas.Write(0, 0, lesson.Title, Tone.Strong);
        canvas.Write(width - stage.Length - 1, 0, $" {stage}", tone);

        if (state.Selected is { } selected)
        {
            DrawSettings(canvas, plan, selected);
            canvas.Write(0, height - 1, "↑↓ строка, ←→ изменить, пробел - начать, Enter или Esc - к нотам", Tone.Dim);
            return canvas;
        }

        var (first, end) = plan.IsLoop ? (plan.FromBar - 1, plan.ToBar) : (0, lesson.Bars.Count);
        var cursor = state.Run is { } run ? Math.Max(run.Tick, run.StartTick) : 0;
        _score.Draw(canvas, HeaderRows, height - HeaderRows - FooterRows, state.ShowLegend, state.Run?.Score, cursor, first, end, plan.IsLoop);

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

    private string Header(PracticeState state)
    {
        var plan = state.Plan;
        var tempo = state is { IsActive: true, Run: { } run } ? run.Tempo : plan.Tempo;
        var head = $"темп {tempo} ({100.0 * tempo / lesson.Tempo:F0}%)  уровень: {Level(plan.Level)}  ";
        if (!plan.IsLoop)
        {
            return $"{head}отсчёт: {plan.CountInBars}";
        }

        return state is { IsActive: true, Run.Passes: [.., var last] }
            ? $"{head}прошлый проход: {last.Summary.SuccessPercent ?? 0:F0}%"
            : $"{head}отсчёт: {plan.CountInBars}  повтор {plan.FromBar}-{plan.ToBar}{(plan.Grows ? ", темп растёт" : "")}";
    }

    private static void DrawSettings(CellCanvas canvas, PracticePlan plan, PlanField selected)
    {
        canvas.Write(0, HeaderRows + 1, "Как играть", Tone.Strong);
        foreach (var (index, field) in plan.Fields.Index())
        {
            var (title, value) = Setting(plan, field);
            canvas.Write(0, HeaderRows + 2 + index, $"{(field == selected ? '>' : ' ')} {title,-36}{value}", field == selected ? Tone.Warning : Tone.Normal);
        }
    }

    private static (string Title, string Value) Setting(PracticePlan plan, PlanField field) => field switch
    {
        PlanField.Tempo => ("Темп", $"{plan.Tempo}"),
        PlanField.Level => ("Уровень точности", Level(plan.Level)),
        PlanField.CountIn => ("Тактов отсчёта", $"{plan.CountInBars}"),
        PlanField.Loop => ("Повтор тактов", YesNo(plan.IsLoop)),
        PlanField.FromBar => ("  с такта", $"{plan.FromBar}"),
        PlanField.ToBar => ("  по такт", $"{plan.ToBar}"),
        PlanField.Passes => ("  Сколько проходов", plan.Passes == 0 ? "до остановки" : $"{plan.Passes}"),
        PlanField.Grows => ("  Менять темп по результатам", YesNo(plan.Grows)),
        PlanField.Step => ("    на сколько", $"{plan.Growth.Step}"),
        PlanField.MinTempo => ("    не ниже", $"{plan.MinTempo}"),
        PlanField.MaxTempo => ("    не выше", $"{plan.MaxTempo}"),
        PlanField.Percent => ("    удачный проход - от", $"{plan.Growth.Percent}%"),
        PlanField.InRow => ("    менять после, проходов подряд", $"{plan.Growth.InRow}"),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private static string YesNo(bool value) => value ? "да" : "нет";

    private static IEnumerable<string> Wrap(string text, int width) => text.Split('\n').SelectMany(line => WrapLine(line, width));

    private static IEnumerable<string> WrapLine(string text, int width)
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
        PlayingLesson when state.Plan.IsLoop => ($"проход {state.Run!.Pass + 1}{(state.Plan.Passes == 0 ? "" : $" из {state.Plan.Passes}")}, такт {(int)(state.Run.Tick / lesson.Time.BarTicks) + 1}", Tone.Good),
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

        if (run.Stage is Finished)
        {
            return (state.Plan.IsLoop ? LoopSummary(run.Passes) : Summary(ScoreSummary.Of(run.Score)), Tone.Strong);
        }

        return LastMistake(run.Score) is { Length: > 0 } mistake ? (mistake, Tone.Bad)
            : run.Passes is [.., var last] && LastMistake(last.Score) is { Length: > 0 } earlier ? ($"В прошлом проходе: {earlier}", Tone.Dim)
            : ("", Tone.Normal);
    }

    private static string Summary(ScoreSummary summary)
    {
        if (summary.SuccessPercent is not { } success)
        {
            return "Ничего не сыграно";
        }

        return $"Удачность {success:F0}%, точность ритма {summary.RhythmPercent ?? 0:F0}%{Habit(summary)}. Нот {summary.Hits} из {summary.Notes}, лишних {summary.Extras}";
    }

    private static string Habit(ScoreSummary summary) => summary.Hits == 0 ? "" : summary.MeanDelta.TotalMilliseconds switch
    {
        < -10 and var mean => $", спешите на {-mean:F0} мс",
        > 10 and var mean => $", отстаёте на {mean:F0} мс",
        _ => ", ровно по клику",
    };

    /// <summary>Переход к началу стоит первым: ради него такты и повторяют.</summary>
    private static string LoopSummary(IReadOnlyList<PassResult> passes)
    {
        var summary = ScoreSummary.Of([.. passes.Select(pass => pass.Score)]);
        if (summary.SuccessPercent is not { } success)
        {
            return "Ничего не сыграно";
        }

        var seam = SeamSummary.Of(passes);
        var gap = seam.MeanGap?.TotalMilliseconds switch
        {
            null => "",
            > 10 and var ms => $", пауза перед первой долей {ms:F0} мс",
            < -10 and var ms => $", начинаете раньше на {-ms:F0} мс",
            _ => ", без паузы",
        };
        var (slowest, fastest) = (passes.Min(pass => pass.Tempo), passes.Max(pass => pass.Tempo));
        var tempo = slowest == fastest ? $"{slowest}" : $"{slowest}-{fastest}";
        return (seam.Total == 0 ? "" : $"Переход к началу: чисто {seam.Clean} из {seam.Total}{gap}\n")
            + $"Проходов {passes.Count}, темп {tempo}, удачность {success:F0}%, ритм {summary.RhythmPercent ?? 0:F0}%{Habit(summary)}";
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
        Finished => "пробел - ещё раз, ←→ темп, ↑↓ уровень, Enter - повтор тактов, Esc - выйти",
        null => "пробел - начать, ←→ темп, ↑↓ уровень, Enter - повтор тактов, Esc - выйти",
    };

    private static string Level(HitLevel level) => level switch
    {
        HitLevel.Medium => "средний",
        HitLevel.Strict => "строгий",
        _ => "новичок",
    };
}
