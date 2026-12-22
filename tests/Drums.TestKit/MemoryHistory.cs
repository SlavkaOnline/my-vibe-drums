using System.Collections.Immutable;
using Drums.App;

namespace Drums.TestKit;

/// <summary>История в памяти. С причиной отказа ведёт себя как недоступный диск.</summary>
public sealed class MemoryHistory : IPracticeHistory
{
    public ImmutableList<PracticeRecord> Records { get; private set; } = [];

    public string? Broken { get; set; }

    public HistorySaving Save(PracticeRecord record)
    {
        if (Broken is { } reason)
        {
            return new HistoryUnavailable(reason);
        }

        Records = Records.Add(record);
        return new HistorySaved();
    }

    public HistoryResult Load(string? lessonId = null) => Broken is { } reason
        ? new HistoryUnavailable(reason)
        : new HistoryLoaded([.. Records.Select(PastPractice.Of).Where(past => lessonId is null || past.LessonId == lessonId).Reverse()]);
}
