using Drums.Core;

namespace Drums.App;

/// <summary>Слова о ходе урока и его итоге, общие для всех интерфейсов.</summary>
public static class PracticeTexts
{
    /// <summary>Что сейчас происходит: «отсчёт: 3», «такт 2 из 4», «пауза».</summary>
    public static string Stage(PracticeState state) => state.Run?.Stage switch
    {
        _ when !state.IsActive && state.Plan.IsLoop && !state.ShowsOutcome =>
            state.Plan.FromBar == state.Plan.ToBar ? $"будет только такт {state.Plan.FromBar}" : $"будут такты {state.Plan.FromBar}-{state.Plan.ToBar}",
        null => "готов",
        CountingIn => $"отсчёт: {BeatsLeft(state.Run!)}",
        PlayingLesson when !state.Run!.Awaited.IsEmpty => $"жду: {string.Join(", ", state.Run.Awaited.Select(Name))}",
        PlayingLesson when state.Plan.IsLoop => $"проход {state.Run!.Pass + 1}{(state.Plan.Passes == 0 ? "" : $" из {state.Plan.Passes}")}, такт {BarOf(state.Run)}{Muted(state)}",
        PlayingLesson => $"такт {Math.Min(state.Lesson.Bars.Count, BarOf(state.Run!))} из {state.Lesson.Bars.Count}{Muted(state)}",
        Paused paused => paused.Problem is null ? "пауза" : "остановлено",
        Finished finished => finished.Complete ? "сыграно" : "остановлено раньше конца",
    };

    private static int BarOf(PracticeSnapshot run) => (int)(run.Tick / run.Lesson.Time.BarTicks) + 1;

    public static string WaitSummary(PracticeReport report) =>
        $"Разбор закончен. Неверных ударов: {report.Mistakes.Extras}, верных нот: {report.Summary.Hits}";

    public static string Limbs(LimbGap gap)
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

    public static string Evenly(Evenness even) =>
        $"Ровность: промежутки гуляют на {even.MeanError.TotalMilliseconds:F0} мс" + even.DriftPerBar.TotalMilliseconds switch
        {
            <= -10 and var faster => $", ускоряетесь на {-faster:F0} мс за такт",
            >= 10 and var slower => $", замедляетесь на {slower:F0} мс за такт",
            _ => ", темп держите",
        };

    public static string Mistakes(MistakeCounts counts)
    {
        var kinds = ((string Name, int Count)[])
        [
            ("пропусков", counts.Missed), ("не тот барабан", counts.WrongDrum), ("не та зона", counts.WrongZone),
            ("не то открытие хай-хэта", counts.WrongOpening), ("лишних ударов", counts.Extras),
        ];
        var found = kinds.Where(kind => kind.Count > 0).Select(kind => $"{kind.Name} {kind.Count}").ToList();
        return found.Count == 0 ? "Без ошибок" : $"Ошибки: {string.Join(", ", found)}";
    }

    public static string Summary(ScoreSummary summary)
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
    public static string LoopSummary(IReadOnlyList<PassResult> passes)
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
    public static string LastMistake(Score score)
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

    public static string Name(Recognition pad) => pad switch
    {
        KnownPad known => DrumNames.Short(known.Pad.Drum),
        UnknownNote unknown => $"нота {unknown.Note}, она не настроена",
    };

    private static string Muted(PracticeState state) => state.Run is { IsMuted: true } ? ", без клика" : "";

    private static int BeatsLeft(PracticeSnapshot run) =>
        Math.Max(1, (int)Math.Ceiling((run.StartTick - run.Tick) * run.Lesson.Time.Unit / Lesson.TicksPerWhole));

    public static string Level(HitLevel level) => level switch
    {
        HitLevel.FirstSteps => "первые шаги",
        HitLevel.Medium => "средний",
        HitLevel.Strict => "строгий",
        _ => "новичок",
    };
}
