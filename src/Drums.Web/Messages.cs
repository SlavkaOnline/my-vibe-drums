using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using Drums.App;
using Drums.Core;

namespace Drums.Web;

// Сообщения странице. Они отделены от доменных типов: переименование в Core не должно ломать страницу.

/// <param name="Version">Сборка программы. Страница от другой сборки перезагрузится.</param>
public sealed record HelloMessage(string Version, string Kind = "hello");

/// <param name="Echo">Время страницы из запроса.</param>
/// <param name="At">Время программы в миллисекундах.</param>
public sealed record PongMessage(double Echo, double At, string Kind = "pong");

public sealed record LessonLine(string Id, string Title, int Tempo, int Bars, string Time);

public sealed record BrokenLine(string File, string Reason);

/// <param name="Problem">Почему урок не открылся.</param>
public sealed record LessonsMessage(ImmutableList<LessonLine> Lessons, ImmutableList<BrokenLine> Broken, string? Problem, string Kind = "lessons")
{
    public static LessonsMessage Of(IReadOnlyList<LessonEntry> entries, string? problem)
    {
        var lessons = ImmutableList.CreateBuilder<LessonLine>();
        var broken = ImmutableList.CreateBuilder<BrokenLine>();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case ReadyLesson { Lesson: var lesson }:
                    lessons.Add(new LessonLine(lesson.Id, lesson.Title, lesson.Tempo, lesson.Bars.Count, $"{lesson.Time.Beats}/{lesson.Time.Unit}"));
                    break;
                case BrokenLesson file:
                    broken.Add(new BrokenLine(Path.GetFileName(file.Path), string.Join("; ", file.Errors.Select(error => $"строка {error.Line}: {error.Reason}"))));
                    break;
            }
        }

        return new LessonsMessage(lessons.ToImmutable(), broken.ToImmutable(), problem);
    }
}

public sealed record HeadLine(int Note, int Place, string Shape, string Stroke, bool Open);

public sealed record ChordLine(int Tick, ImmutableList<HeadLine> Heads, int Flags, bool Dotted, int? Beam);

public sealed record RestLine(int Tick, string Value);

public sealed record TripletLine(int From, int To);

public sealed record VoiceLine(ImmutableList<ChordLine> Chords, ImmutableList<RestLine> Rests, ImmutableList<TripletLine> Triplets)
{
    public static VoiceLine Of(Voice voice) => new(
        voice.Chords.ConvertAll(chord => new ChordLine(
            chord.Tick,
            chord.Heads.ConvertAll(head => new HeadLine(
                head.Note,
                head.Place,
                head.Shape switch { HeadShape.Oval => "oval", HeadShape.Cross => "cross", _ => "edge" },
                head.Stroke switch { Stroke.Accent => "accent", Stroke.Ghost => "ghost", _ => "normal" },
                head.IsOpen)),
            chord.Flags,
            chord.IsDotted,
            chord.Beam)),
        voice.Rests.ConvertAll(rest => new RestLine(rest.Tick, rest.Value switch
        {
            RestValue.Bar => "bar",
            RestValue.Quarter => "quarter",
            RestValue.Eighth => "eighth",
            _ => "sixteenth",
        })),
        voice.Triplets.ConvertAll(triplet => new TripletLine(triplet.From, triplet.To)));
}

public sealed record CountLine(int Tick, string Text);

public sealed record BarLine(int Step, VoiceLine Hands, VoiceLine Feet, ImmutableList<CountLine> Counts);

public sealed record DrumLine(int Place, string Name);

/// <summary>Ноты открытого урока. Номер головки совпадает с местом результата в <see cref="StateMessage.Results"/>.</summary>
public sealed record ScoreMessage(
    string Id, string Title, int Tempo, int Beats, int Unit, int BarTicks, ImmutableList<BarLine> Bars, ImmutableList<DrumLine> Drums, string Kind = "score")
{
    public static ScoreMessage Of(Lesson lesson)
    {
        var used = lesson.Bars.SelectMany(bar => bar.Notes).Select(note => note.Pad.Drum).ToHashSet();
        return new ScoreMessage(
            lesson.Id,
            lesson.Title,
            lesson.Tempo,
            lesson.Time.Beats,
            lesson.Time.Unit,
            lesson.Time.BarTicks,
            ScoreLayout.Of(lesson).Bars.ConvertAll(bar => new BarLine(
                bar.Step, VoiceLine.Of(bar.Hands), VoiceLine.Of(bar.Feet), bar.Counts.ConvertAll(count => new CountLine(count.Tick, count.Text)))),
            Staff.Drums.FindAll(used.Contains).ConvertAll(drum => new DrumLine(Staff.PlaceOf(drum), DrumNames.Short(drum))));
    }
}

/// <param name="Place">Нет, если нота не настроена и барабан неизвестен.</param>
public sealed record ExtraLine(double Tick, int? Place);

/// <param name="Tone">bad или info.</param>
public sealed record NoteLine(string Text, string Tone);

/// <param name="Bar">С единицы.</param>
public sealed record BarResultLine(int Bar, double Percent, int Mistakes);

public sealed record DrumResultLine(string Name, double Percent, int Mistakes);

/// <param name="Lines">Итог словами, теми же, что в терминале.</param>
/// <param name="WorstBar">С единицы. Нет, если слабого такта нет.</param>
public sealed record OutcomeLine(
    double? Success, double? Rhythm, ImmutableList<string> Lines, ImmutableList<BarResultLine> Bars, ImmutableList<DrumResultLine> Drums, int? WorstBar, string? HistoryProblem)
{
    public static OutcomeLine Of(PracticeOutcome outcome, PracticePlan plan, PracticeSnapshot run)
    {
        var report = outcome.Report;
        return new OutcomeLine(
            report.Summary.SuccessPercent,
            report.Summary.RhythmPercent,
            [
                .. (plan.IsLoop ? PracticeTexts.LoopSummary(run.Passes) : PracticeTexts.Summary(report.Summary)).Split('\n'),
                PracticeTexts.Mistakes(report.Mistakes),
                .. report.Limbs.Take(2).Select(PracticeTexts.Limbs),
                .. report.Evenness is { } even ? (string[])[PracticeTexts.Evenly(even)] : [],
            ],
            [.. report.Bars.Select(bar => new BarResultLine(bar.Key + 1, bar.Value.Percent, bar.Value.Mistakes))],
            [.. report.Drums.Select(drum => new DrumResultLine(DrumNames.Short(drum.Key), drum.Value.Percent, drum.Value.Mistakes))],
            report.WorstBar + 1,
            outcome.HistoryProblem);
    }
}

/// <param name="FromTick">Начало показываемых тактов: всего урока или повторяемых.</param>
/// <param name="Repeats">После <paramref name="ToTick"/> снова начнётся <paramref name="FromTick"/>.</param>
/// <param name="Results">По одной букве на ноту: - ждёт, p точно, e рано, l поздно, w ошибка.</param>
public sealed record StateMessage(
    string Stage,
    string StageText,
    int Tempo,
    int? NextTempo,
    int MinTempo,
    int MaxTempo,
    bool Loops,
    int FromTick,
    int ToTick,
    bool Repeats,
    double? Percent,
    double? LastPercent,
    string Results,
    ImmutableList<ExtraLine> Extras,
    NoteLine? Note,
    OutcomeLine? Outcome,
    string Kind = "state")
{
    public static StateMessage Of(PracticeState state)
    {
        var (plan, run) = (state.Plan, state.Run);
        var barTicks = state.Lesson.Time.BarTicks;
        var isActive = state.IsActive;
        return new StateMessage(
            run?.Stage switch { null => "ready", CountingIn => "counting", PlayingLesson => "playing", Paused => "paused", Finished => "finished" },
            PracticeTexts.Stage(state),
            isActive ? run!.Tempo : plan.Tempo,
            isActive ? run!.NextTempo : null,
            Lesson.MinTempo,
            Lesson.MaxTempo,
            plan.IsLoop,
            plan.IsLoop ? (plan.FromBar - 1) * barTicks : 0,
            (plan.IsLoop ? plan.ToBar : plan.Bars) * barTicks,
            plan.IsLoop && (plan.Passes == 0 || run?.Pass + 1 < plan.Passes),
            isActive ? ScoreSummary.Of(run!.Score).SuccessPercent : null,
            isActive && run!.Passes is [.., var last] ? last.Summary.SuccessPercent : null,
            run is null ? "" : string.Concat(run.Score.Notes.Select(note => Letter(note.Result))),
            run is null ? [] : run.Score.Extras.ConvertAll(extra => new ExtraLine(extra.Tick, extra.Pad is KnownPad known ? Staff.PlaceOf(known.Pad.Drum) : null)),
            NoteOf(state),
            state is { ShowsOutcome: true, Outcome: { } outcome } && run is not null ? OutcomeLine.Of(outcome, plan, run) : null);
    }

    private static char Letter(NoteResult result) => result switch
    {
        Pending => '-',
        NoteHit { Timing: Timing.Early } => 'e',
        NoteHit { Timing: Timing.Late } => 'l',
        NoteHit => 'p',
        WrongZone or WrongOpening or WrongDrum or Missed => 'w',
    };

    private static NoteLine? NoteOf(PracticeState state)
    {
        if ((state.Problem ?? (state.Run?.Stage is Paused paused ? paused.Problem : null)) is { } problem)
        {
            return new NoteLine(problem, "bad");
        }

        if (state.Run is not { } run)
        {
            return state.NotSetUp.IsEmpty
                ? null
                : new NoteLine($"Не настроены: {string.Join(", ", state.NotSetUp.Select(DrumNames.Short))}. Эти ноты будут считаться пропущенными.", "info");
        }

        return PracticeTexts.LastMistake(run.Score) is { Length: > 0 } mistake ? new NoteLine(mistake, "bad")
            : run.Passes is [.., var last] && state.IsActive && PracticeTexts.LastMistake(last.Score) is { Length: > 0 } earlier ? new NoteLine($"В прошлом проходе: {earlier}", "info")
            : null;
    }
}

/// <summary>Где ползунок. Между сообщениями страница двигает его сама.</summary>
/// <param name="Tick">От начала урока, на отсчёте раньше места начала.</param>
/// <param name="StartTick">Место, с которого идёт или пойдёт игра.</param>
/// <param name="At">Когда это было верно, время программы в миллисекундах.</param>
public sealed record PositionMessage(double Tick, int StartTick, int Tempo, bool Moves, double At, string Kind = "position")
{
    public static PositionMessage Of(PracticeState state, TimeSpan at) => state.Run is { } run
        ? new PositionMessage(run.Tick, run.StartTick, run.Tempo, run.Stage is CountingIn or PlayingLesson, at.TotalMilliseconds)
        : new PositionMessage(0, 0, state.Plan.Tempo, Moves: false, at.TotalMilliseconds);
}

internal static class Wire
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[] Pack<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message, Json);
}
