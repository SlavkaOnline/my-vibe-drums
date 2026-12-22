using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Когда и насколько менять темп при повторе.</summary>
/// <param name="Percent">Удачность, с которой проход считается успешным.</param>
/// <param name="InRow">Сколько успешных или неуспешных проходов подряд меняют темп.</param>
public sealed record TempoGrowth(int Step, int Percent, int InRow)
{
    public static TempoGrowth Default { get; } = new(5, 85, 2);

    /// <summary>Темп следующего прохода. Считаются только последние проходы подряд в нынешнем темпе.</summary>
    public int Next(IReadOnlyList<PassResult> passes, int tempo, int min, int max)
    {
        var last = passes.Skip(passes.Count - InRow).Select(pass => pass.Tempo == tempo ? pass.Summary.SuccessPercent : null).ToList();
        var next = last.Count < InRow ? tempo
            : last.TrueForAll(percent => percent >= Percent) ? tempo + Step
            : last.TrueForAll(percent => percent < Percent) ? tempo - Step
            : tempo;
        return Math.Clamp(next, min, max);
    }

    public bool IsValid => Step is >= 1 and <= 20 && Percent is >= 50 and <= 100 && InRow is >= 1 and <= 5;
}

/// <summary>Авторост темпа в заданных границах.</summary>
public sealed record TempoRamp(TempoGrowth Growth, int Min, int Max);

/// <summary>Урок один раз от начала до конца.</summary>
public sealed record WholeLesson;

/// <summary>Такты подряд по кругу.</summary>
/// <param name="FirstBar">С нуля.</param>
/// <param name="EndBar">Такт сразу за последним повторяемым.</param>
/// <param name="Passes">Число проходов, 0 - до остановки.</param>
/// <param name="Ramp">Нет, если темп не меняется.</param>
public sealed record LoopedBars(int FirstBar, int EndBar, int Passes, TempoRamp? Ramp);

/// <summary>Ползунок ждёт верного удара, ритм не оценивается.</summary>
/// <param name="FirstBar">С нуля.</param>
/// <param name="EndBar">Такт сразу за последним.</param>
/// <param name="Passes">Число проходов, 0 - до остановки.</param>
public sealed record WaitForNotes(int FirstBar, int EndBar, int Passes);

public union PracticeMode(WholeLesson, LoopedBars, WaitForNotes);

/// <summary>Always - клик всё время, Alternates - с перерывами, CountInOnly - только на отсчёте.</summary>
public enum ClickPlan { Always, Alternates, CountInOnly }

public enum PlanField { Tempo, Level, CountIn, Loop, FromBar, ToBar, Passes, Grows, Step, MinTempo, MaxTempo, Percent, InRow, Click, Audible, Silent, Wait }

/// <summary>Как играть урок: темп, уровень, отсчёт, повтор и авторост темпа.</summary>
/// <param name="FromBar">Первый повторяемый такт, с единицы.</param>
/// <param name="ToBar">Последний повторяемый такт включительно.</param>
/// <param name="Passes">Число проходов, 0 - до остановки.</param>
/// <param name="Grows">Менять темп по результатам проходов. Работает только при повторе.</param>
public sealed record PracticePlan(
    int Bars,
    int Tempo,
    HitLevel Level,
    int CountInBars,
    bool IsLoop,
    int FromBar,
    int ToBar,
    int Passes,
    bool Grows,
    int MinTempo,
    int MaxTempo,
    TempoGrowth Growth)
{
    private const int MaxPasses = 50;

    /// <summary>Ждать верного удара. Темп, отсчёт и клик тогда не нужны.</summary>
    public bool Waits { get; init; }

    public ClickPlan Click { get; init; }

    public int AudibleBars { get; init; } = 2;

    public int SilentBars { get; init; } = 2;

    public Muting? Muting => Click switch
    {
        ClickPlan.Alternates => new Muting(AudibleBars, SilentBars),
        ClickPlan.CountInOnly => new Muting(0, 1),
        _ => null,
    };

    public static PracticePlan For(Lesson lesson, AppSettings settings) => new(
        lesson.Bars.Count,
        lesson.Tempo,
        settings.Level,
        settings.Metronome.CountInBars,
        IsLoop: false,
        FromBar: 1,
        ToBar: lesson.Bars.Count,
        Passes: 0,
        Grows: false,
        lesson.TempoAt(70),
        lesson.TempoAt(130),
        settings.Growth)
    {
        Click = lesson.Muting switch { null => ClickPlan.Always, { Audible: 0 } => ClickPlan.CountInOnly, _ => ClickPlan.Alternates },
        AudibleBars = lesson.Muting is { Audible: > 0 and var audible } ? audible : 2,
        SilentBars = lesson.Muting is { Audible: > 0, Silent: var silent } ? silent : 2,
    };

    public PracticeMode Mode => Waits
        ? (IsLoop ? new WaitForNotes(FromBar - 1, ToBar, Passes) : new WaitForNotes(0, Bars, 1))
        : IsLoop
        ? new LoopedBars(FromBar - 1, ToBar, Passes, Grows ? new TempoRamp(Growth, MinTempo, MaxTempo) : null)
        : new WholeLesson();

    /// <summary>Что сейчас имеет смысл менять.</summary>
    public ImmutableList<PlanField> Fields => Waits
    ?
    [
        PlanField.Loop,
        .. IsLoop ? (PlanField[])[PlanField.FromBar, PlanField.ToBar, PlanField.Passes] : [],
        PlanField.Wait,
    ]
    :
    [
        PlanField.Tempo, PlanField.Level, PlanField.CountIn, PlanField.Loop,
        .. IsLoop ? (PlanField[])[PlanField.FromBar, PlanField.ToBar, PlanField.Passes, PlanField.Grows] : [],
        .. IsLoop && Grows ? (PlanField[])[PlanField.Step, PlanField.MinTempo, PlanField.MaxTempo, PlanField.Percent, PlanField.InRow] : [],
        PlanField.Click,
        .. Click is ClickPlan.Alternates ? (PlanField[])[PlanField.Audible, PlanField.Silent] : [],
        PlanField.Wait,
    ];

    /// <param name="by">1 - больше, -1 - меньше.</param>
    public PracticePlan Change(PlanField field, int by) => field switch
    {
        PlanField.Tempo => WithTempo(Math.Clamp(Tempo + by, Lesson.MinTempo, Lesson.MaxTempo)),
        PlanField.Level => this with { Level = (HitLevel)Math.Clamp((int)Level + by, 0, (int)HitLevel.Strict) },
        PlanField.CountIn => this with { CountInBars = Math.Clamp(CountInBars + by, 1, 4) },
        PlanField.Loop => this with { IsLoop = !IsLoop },
        PlanField.FromBar => this with { FromBar = Math.Clamp(FromBar + by, 1, ToBar) },
        PlanField.ToBar => this with { ToBar = Math.Clamp(ToBar + by, FromBar, Bars) },
        PlanField.Passes => this with { Passes = Math.Clamp(Passes + by, 0, MaxPasses) },
        PlanField.Grows => this with { Grows = !Grows },
        PlanField.Step => this with { Growth = Growth with { Step = Math.Clamp(Growth.Step + by, 1, 20) } },
        PlanField.MinTempo => this with { MinTempo = Math.Clamp(MinTempo + by, Lesson.MinTempo, Tempo) },
        PlanField.MaxTempo => this with { MaxTempo = Math.Clamp(MaxTempo + by, Tempo, Lesson.MaxTempo) },
        PlanField.Percent => this with { Growth = Growth with { Percent = Math.Clamp(Growth.Percent + (5 * by), 50, 100) } },
        PlanField.InRow => this with { Growth = Growth with { InRow = Math.Clamp(Growth.InRow + by, 1, 5) } },
        PlanField.Click => this with { Click = (ClickPlan)Math.Clamp((int)Click + by, 0, (int)ClickPlan.CountInOnly) },
        PlanField.Audible => this with { AudibleBars = Math.Clamp(AudibleBars + by, 1, Muting.MaxBars) },
        PlanField.Silent => this with { SilentBars = Math.Clamp(SilentBars + by, 1, Muting.MaxBars) },
        PlanField.Wait => this with { Waits = !Waits },
        _ => this,
    };

    /// <summary>Сдвигает выбранные для повтора такты. Без выбора начинает с ближайшего края урока.</summary>
    public PracticePlan MoveBars(int by)
    {
        if (!IsLoop || (FromBar == 1 && ToBar == Bars))
        {
            var bar = by > 0 ? 1 : Bars;
            return this with { IsLoop = true, FromBar = bar, ToBar = bar };
        }

        var step = Math.Clamp(by, 1 - FromBar, Bars - ToBar);
        return this with { FromBar = FromBar + step, ToBar = ToBar + step };
    }

    /// <summary>Добавляет к выбранным тактам следующий или убирает последний.</summary>
    public PracticePlan ResizeBars(int by) => IsLoop ? Change(PlanField.ToBar, by) : MoveBars(by);

    // Границы автороста всегда охватывают начальный темп.
    private PracticePlan WithTempo(int tempo) =>
        this with { Tempo = tempo, MinTempo = Math.Min(MinTempo, tempo), MaxTempo = Math.Max(MaxTempo, tempo) };
}
