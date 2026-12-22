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

        if (state is { ShowsOutcome: true, Outcome: { } outcome, Run: { } done })
        {
            DrawOutcome(canvas, outcome, plan, done);
            return canvas;
        }

        // Пока не играем, видны все такты, а выбранные подсвечены. В игре остаются только повторяемые.
        var loops = plan.IsLoop && state.IsActive;
        var (first, end) = loops ? (plan.FromBar - 1, plan.ToBar) : (0, lesson.Bars.Count);
        var cursor = plan.IsLoop && !loops ? (plan.FromBar - 1) * lesson.Time.BarTicks
            : state.Run is { } run ? Math.Max(run.Tick, run.StartTick) : 0;
        var picked = plan.IsLoop && !loops ? (plan.FromBar - 1, plan.ToBar) : default;
        _score.Draw(canvas, HeaderRows, height - HeaderRows - FooterRows, state.ShowLegend, state.Run?.Score, cursor, first, end, loops, picked);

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
        if (plan.Waits)
        {
            return $"ожидание ноты, без ритма и клика{(plan.IsLoop ? $"  повтор {plan.FromBar}-{plan.ToBar}" : "")}";
        }

        var tempo = state is { IsActive: true, Run: { } run } ? run.Tempo : plan.Tempo;
        var next = state is { IsActive: true, Run.NextTempo: { } coming } ? $" → {coming}" : "";
        var head = $"темп {tempo}{next} ({100.0 * tempo / lesson.Tempo:F0}%)  уровень: {Level(plan.Level)}  ";
        if (state is { IsActive: true, Run: { } active })
        {
            // Ноты, до которых ползунок ещё не дошёл, процент не снижают.
            var last = active.Passes is [.., var pass] ? $"прошлый проход: {pass.Summary.SuccessPercent ?? 0:F0}%  " : "";
            var now = ScoreSummary.Of(active.Score).SuccessPercent is { } success ? $"сейчас: {success:F0}%" : "";
            if ((last + now).TrimEnd() is { Length: > 0 } progress)
            {
                return head + progress;
            }
        }

        return $"{head}отсчёт: {plan.CountInBars}{ClickNote(plan)}{(plan.IsLoop ? $"  повтор {plan.FromBar}-{plan.ToBar}{(plan.Grows ? ", темп растёт" : "")}" : "")}";
    }

    private static string ClickNote(PracticePlan plan) => plan.Click switch
    {
        ClickPlan.Alternates => $"  клик: {plan.AudibleBars} через {plan.SilentBars}",
        ClickPlan.CountInOnly => "  клик: отсчёт",
        _ => "",
    };

    private static void DrawSettings(CellCanvas canvas, PracticePlan plan, PlanField selected)
    {
        canvas.Write(0, HeaderRows + 1, "Как играть", Tone.Strong);
        foreach (var (index, field) in plan.Fields.Index())
        {
            var (title, value) = Setting(plan, field);
            canvas.Write(0, HeaderRows + 2 + index, $"{(field == selected ? '>' : ' ')} {title,-36}{value}", field == selected ? Tone.Warning : Tone.Normal);
        }
    }

    private static void DrawOutcome(CellCanvas canvas, PracticeOutcome outcome, PracticePlan plan, PracticeSnapshot run)
    {
        const int maxLimbs = 2;
        const int drumsColumn = 38;
        var report = outcome.Report;
        var y = HeaderRows + 1;
        foreach (var line in Wrap(plan.Waits ? WaitSummary(report) : plan.IsLoop ? LoopSummary(run.Passes) : Summary(report.Summary), canvas.Width))
        {
            canvas.Write(0, y++, line, Tone.Strong);
        }

        foreach (var line in plan.Waits ? [] : Wrap(Mistakes(report.Mistakes), canvas.Width))
        {
            canvas.Write(0, y++, line);
        }

        // При ожидании ноты время ударов не измеряется.
        foreach (var gap in plan.Waits ? [] : report.Limbs.Take(maxLimbs))
        {
            canvas.Write(0, y++, Limbs(gap), gap.Together >= 0.85 * gap.Total ? Tone.Good : Tone.Warning);
        }

        if (!plan.Waits && report.Evenness is { } even)
        {
            canvas.Write(0, y++, Evenly(even), even.MeanError.TotalMilliseconds <= 20 ? Tone.Good : Tone.Warning);
        }

        y++;
        var maxRows = Math.Min(9, canvas.Height - 4 - y);
        canvas.Write(0, y, report.Bars.Count > maxRows ? "Самые слабые такты" : "Такты", Tone.Dim);
        canvas.Write(drumsColumn, y, "Барабаны", Tone.Dim);
        var bars = report.Bars.OrderBy(bar => bar.Value.Percent).Take(maxRows).OrderBy(bar => bar.Key);
        foreach (var (row, (bar, place)) in bars.Index())
        {
            DrawPlace(canvas, 0, y + 1 + row, $"{bar + 1}", place, bar == report.WorstBar);
        }

        foreach (var (row, (drum, place)) in report.Drums.Index())
        {
            DrawPlace(canvas, drumsColumn, y + 1 + row, DrumNames.Short(drum), place, isWorst: false);
        }

        if (outcome.HistoryProblem is { } problem)
        {
            canvas.Write(0, canvas.Height - 3, $"Не сохранено: {problem}", Tone.Bad);
        }
        else if (outcome.Previous is { } previous)
        {
            canvas.Write(0, canvas.Height - 3, $"Прошлый раз, {HistoryView.Date(previous.At)}: {HistoryView.Result(previous)}", Tone.Dim);
        }

        if (report.WorstBar is { } worst)
        {
            canvas.Write(0, canvas.Height - 2, $"Слабее всего такт {worst + 1}. Enter - повторить его отдельно", Tone.Warning);
        }

        canvas.Write(0, canvas.Height - 1, plan.Waits ? "пробел - ещё раз, Esc - к нотам" : "пробел - ещё раз, ←→ темп, ↑↓ уровень, Shift+←→ выбрать такт, Esc - к нотам", Tone.Dim);
    }

    private static void DrawPlace(CellCanvas canvas, int x, int y, string name, PlaceReport place, bool isWorst)
    {
        const int barLength = 10;
        var filled = (int)Math.Round(place.Percent / 100 * barLength);
        var tone = place.Percent >= 85 ? Tone.Good : place.Percent >= 60 ? Tone.Warning : Tone.Bad;
        canvas.Write(x, y, $"{(isWorst ? '>' : ' ')} {name,-8}", isWorst ? Tone.Warning : Tone.Normal);
        canvas.Write(x + 10, y, $"{new string('#', filled)}{new string('.', barLength - filled)} {place.Percent,3:F0}%", tone);
        canvas.Write(x + 26, y, place.Mistakes == 0 ? "" : $"ошибок {place.Mistakes}", Tone.Dim);
    }

    private static string WaitSummary(PracticeReport report) =>
        $"Разбор закончен. Неверных ударов: {report.Mistakes.Extras}, верных нот: {report.Summary.Hits}";

    private static string Limbs(LimbGap gap)
    {
        const double noticeable = 10;
        var foot = DrumNames.Short(gap.Foot);
        var habit = gap.MeanGap.TotalMilliseconds switch
        {
            >= noticeable and var late => $"{foot.ToLowerInvariant()} позже на {late:F0} мс",
            <= -noticeable and var early => $"{foot.ToLowerInvariant()} раньше на {-early:F0} мс",
            _ => gap.Together == gap.Total ? "ровно" : "расходятся в обе стороны",
        };
        return $"{foot} и {DrumNames.Short(gap.Hand).ToLowerInvariant()}: вместе {gap.Together} из {gap.Total}, {habit}";
    }

    private static string Evenly(Evenness even) =>
        $"Ровность: промежутки гуляют на {even.MeanError.TotalMilliseconds:F0} мс" + even.DriftPerBar.TotalMilliseconds switch
        {
            <= -10 and var faster => $", ускоряетесь на {-faster:F0} мс за такт",
            >= 10 and var slower => $", замедляетесь на {slower:F0} мс за такт",
            _ => ", темп держите",
        };

    private static string Mistakes(MistakeCounts counts)
    {
        var kinds = ((string Name, int Count)[])
        [
            ("пропусков", counts.Missed), ("не тот барабан", counts.WrongDrum), ("не та зона", counts.WrongZone),
            ("не то открытие хай-хэта", counts.WrongOpening), ("лишних ударов", counts.Extras),
        ];
        var found = kinds.Where(kind => kind.Count > 0).Select(kind => $"{kind.Name} {kind.Count}").ToList();
        return found.Count == 0 ? "Без ошибок" : $"Ошибки: {string.Join(", ", found)}";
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
        PlanField.Click => ("Клик", plan.Click switch { ClickPlan.Alternates => "с перерывами", ClickPlan.CountInOnly => "только на отсчёте", _ => "всё время" }),
        PlanField.Audible => ("  тактов с кликом", $"{plan.AudibleBars}"),
        PlanField.Silent => ("  тактов без клика", $"{plan.SilentBars}"),
        PlanField.Wait => ("Ждать верного удара, без ритма", YesNo(plan.Waits)),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private static string YesNo(bool value) => value ? "да" : "нет";

    internal static IEnumerable<string> Wrap(string text, int width) => text.Split('\n').SelectMany(line => WrapLine(line, width));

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
        _ when !state.IsActive && state.Plan.IsLoop && !state.ShowsOutcome =>
            (state.Plan.FromBar == state.Plan.ToBar ? $"будет только такт {state.Plan.FromBar}" : $"будут такты {state.Plan.FromBar}-{state.Plan.ToBar}", Tone.Warning),
        null => ("готов", Tone.Dim),
        CountingIn => ($"отсчёт: {BeatsLeft(state.Run!)}", Tone.Warning),
        PlayingLesson when !state.Run!.Awaited.IsEmpty => ($"жду: {string.Join(", ", state.Run.Awaited.Select(Name))}", Tone.Good),
        PlayingLesson when state.Plan.IsLoop => ($"проход {state.Run!.Pass + 1}{(state.Plan.Passes == 0 ? "" : $" из {state.Plan.Passes}")}, такт {(int)(state.Run.Tick / lesson.Time.BarTicks) + 1}{Muted(state)}", Tone.Good),
        PlayingLesson => ($"такт {Math.Min(lesson.Bars.Count, (int)(state.Run!.Tick / lesson.Time.BarTicks) + 1)} из {lesson.Bars.Count}{Muted(state)}", Tone.Good),
        Paused paused => (paused.Problem is null ? "пауза" : "остановлено", Tone.Warning),
        Finished finished => (finished.Complete ? "сыграно" : "остановлено раньше конца", Tone.Strong),
    };

    private static string Muted(PracticeState state) => state.Run is { IsMuted: true } ? ", без клика" : "";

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
                : ($"Не настроены: {string.Join(", ", state.NotSetUp.Select(DrumNames.Short))}. {(state.Plan.Waits ? "Их ноты не ожидаются." : "Эти ноты будут считаться пропущенными.")}", Tone.Warning);
        }

        if (run.Stage is Finished)
        {
            return (state.Plan.Waits ? "Разбор закончен" : state.Plan.IsLoop ? LoopSummary(run.Passes) : Summary(ScoreSummary.Of(run.Score)), Tone.Strong);
        }

        if (state.Plan.Waits)
        {
            return (run.Score.Extras is [var wrong, ..] ? $"Не тот барабан: {Name(wrong.Pad)}" : LastMistake(run.Score), Tone.Bad);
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

    private static string Name(Pad pad)
    {
        var zone = pad.Zone switch { Zone.Rim => " (обод)", Zone.Edge => " (край)", _ => "" };
        return $"{DrumNames.Short(pad.Drum)}{(pad.Opening is Opening.Open ? " открытый" : "")}{zone}";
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
        CountingIn or PlayingLesson when state.Plan.Waits => "пробел - пауза, Tab - подписи, Esc - закончить",
        Paused when state.Plan.Waits => "пробел - продолжить, Tab - подписи, Esc - закончить",
        CountingIn or PlayingLesson => "пробел - пауза, ←→ темп, Tab - подписи, Esc - закончить",
        Paused => "пробел - продолжить, ←→ темп, Tab - подписи, Esc - закончить",
        Finished or null when state.Plan.IsLoop => "пробел - повторять, ←→ темп, Shift+←→ такт, [ ] сколько, Esc - весь урок",
        Finished or null when state.Plan.Waits => "пробел - играть, Shift+←→ выбрать такт, Enter - ещё, Esc - выйти",
        Finished or null => "пробел играть, ←→ темп, Shift+←→ такт, ↑↓ уровень, Enter ещё, Esc - выйти",
    };

    private static string Level(HitLevel level) => level switch
    {
        HitLevel.FirstSteps => "первые шаги",
        HitLevel.Medium => "средний",
        HitLevel.Strict => "строгий",
        _ => "новичок",
    };
}
