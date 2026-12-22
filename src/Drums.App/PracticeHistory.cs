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

/// <summary>Что играли. Разбор с ожиданием ноты в удачность и ритм не входит.</summary>
public enum PracticeKind { Whole, Loop, Wait }

/// <summary>Строка истории.</summary>
/// <param name="ContentHash">Версия нот. Результаты разных версий не сравниваются.</param>
/// <param name="FromBar">Первый сыгранный такт с единицы.</param>
/// <param name="ToBar">Последний такт включительно.</param>
public sealed record PastPractice(
    DateTimeOffset At,
    string LessonId,
    string Title,
    string ContentHash,
    PracticeKind Kind,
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
    public double? SuccessPercent => Kind is PracticeKind.Wait ? null : ScoreSummary.Success(Hits, Notes, Extras);

    public double? RhythmPercent => Kind is PracticeKind.Wait ? null : ScoreSummary.Rhythm(Perfect, Hits);

    public static PastPractice Of(PracticeRecord record)
    {
        var summary = ScoreSummary.Of([.. record.Passes.Select(pass => pass.Score)]);
        var (kind, from, to) = record.Mode switch
        {
            LoopedBars loop => (PracticeKind.Loop, loop.FirstBar + 1, loop.EndBar),
            WaitForNotes wait => (PracticeKind.Wait, wait.FirstBar + 1, wait.EndBar),
            WholeLesson => (PracticeKind.Whole, 1, record.Lesson.Bars.Count),
        };
        return new PastPractice(
            record.At, record.Lesson.Id, record.Lesson.Title, record.Lesson.ContentHash(), kind, from, to, record.IsComplete,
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
