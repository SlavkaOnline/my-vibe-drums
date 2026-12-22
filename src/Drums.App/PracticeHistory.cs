using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Законченная тренировка со всеми результатами.</summary>
/// <param name="IsComplete">Не остановлена раньше конца.</param>
public sealed record PracticeRecord(
    DateTimeOffset At,
    Lesson Lesson,
    PracticeMode Mode,
    HitWindows Windows,
    bool IsComplete,
    ImmutableList<PassResult> Passes);

/// <summary>Строка истории.</summary>
/// <param name="ContentHash">Версия нот. Результаты разных версий не сравниваются.</param>
/// <param name="FromBar">Первый сыгранный такт с единицы.</param>
/// <param name="ToBar">Последний такт включительно.</param>
public sealed record PastPractice(
    DateTimeOffset At,
    string LessonId,
    string Title,
    string ContentHash,
    bool IsLoop,
    int FromBar,
    int ToBar,
    bool IsComplete,
    int Passes,
    int MinTempo,
    int MaxTempo,
    int Notes,
    int Hits,
    int Perfect,
    int Extras)
{
    public double? SuccessPercent => ScoreSummary.Success(Hits, Notes, Extras);

    public double? RhythmPercent => ScoreSummary.Rhythm(Perfect, Hits);

    public static PastPractice Of(PracticeRecord record)
    {
        var summary = ScoreSummary.Of([.. record.Passes.Select(pass => pass.Score)]);
        var (isLoop, from, to) = record.Mode switch
        {
            LoopedBars loop => (true, loop.FirstBar + 1, loop.EndBar),
            WholeLesson => (false, 1, record.Lesson.Bars.Count),
        };
        return new PastPractice(
            record.At, record.Lesson.Id, record.Lesson.Title, record.Lesson.ContentHash(), isLoop, from, to, record.IsComplete,
            record.Passes.Count, record.Passes.Min(pass => pass.Tempo), record.Passes.Max(pass => pass.Tempo),
            summary.Notes, summary.Hits, summary.Perfect, summary.Extras);
    }
}

public sealed record HistorySaved;

/// <param name="Practices">От новых к старым.</param>
public sealed record HistoryLoaded(ImmutableList<PastPractice> Practices);

public sealed record HistoryUnavailable(string Reason);

public union HistorySaving(HistorySaved, HistoryUnavailable);

public union HistoryResult(HistoryLoaded, HistoryUnavailable);

public interface IPracticeHistory
{
    /// <summary>Записывает тренировку целиком или не записывает ничего.</summary>
    HistorySaving Save(PracticeRecord record);

    /// <param name="lessonId">Без него - тренировки всех уроков.</param>
    HistoryResult Load(string? lessonId = null);
}
