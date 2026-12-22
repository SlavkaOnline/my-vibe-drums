using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Microsoft.Data.Sqlite;

namespace Drums.IntegrationTests;

public sealed class SqlitePracticeHistoryTests : IDisposable
{
    private static readonly DateTimeOffset Evening = new(2026, 12, 22, 19, 30, 0, TimeSpan.Zero);
    private readonly string _home = Directory.CreateTempSubdirectory("drums").FullName;

    private string Db => Path.Combine(_home, "stats.db");

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void Practices_survive_restart_and_go_from_newest_to_oldest()
    {
        var first = Record(Evening, "a", hits: 1);
        var second = Record(Evening.AddDays(1), "a", hits: 2);
        var other = Record(Evening.AddDays(2), "b", hits: 2);
        foreach (var record in (PracticeRecord[])[first, second, other])
        {
            Assert.IsType<HistorySaved>(new SqlitePracticeHistory(_home).Save(record).Value);
        }

        Assert.Equal([PastPractice.Of(other), PastPractice.Of(second), PastPractice.Of(first)], Load());
        Assert.Equal([PastPractice.Of(second), PastPractice.Of(first)], Load("a"));
        Assert.Equal([100.0, 50], Load("a").Select(past => past.SuccessPercent));
    }

    [Fact]
    public void Every_note_result_and_extra_hit_is_stored()
    {
        Save(Record(Evening, "a", hits: 1, new PlayedHit(TimeSpan.FromMilliseconds(500), 6, new UnknownNote(77), 90)));

        Assert.Equal(["0|0|0|Snare|Hit|Late|60|100", "0|0|24|Snare|Missed|||"], Query(
            "SELECT pass, bar, tick, drum, result, timing, CAST(delta_ms AS INTEGER), velocity FROM note_results ORDER BY tick"));
        Assert.Equal(["0|0|6||77|90"], Query("SELECT pass, bar, CAST(tick AS INTEGER), drum, note, velocity FROM extra_hits"));
    }

    [Fact]
    public void Waiting_practice_is_stored_without_success_and_rhythm()
    {
        var record = Record(Evening, "a", hits: 2) with { Mode = new WaitForNotes(0, 1, 1) };
        Save(record);

        var past = Assert.Single(Load());
        Assert.Equal(PastPractice.Of(record), past);
        Assert.Equal((PracticeKind.Wait, null, null), (past.Kind, past.SuccessPercent, past.RhythmPercent));
    }

    [Fact]
    public void Interrupted_save_leaves_no_trace()
    {
        Save(Record(Evening, "a", hits: 2));
        Query("CREATE TRIGGER fail BEFORE INSERT ON extra_hits BEGIN SELECT RAISE(ABORT, 'диск полон'); END");

        var saving = new SqlitePracticeHistory(_home).Save(
            Record(Evening.AddDays(1), "a", hits: 1, new PlayedHit(TimeSpan.Zero, 6, new UnknownNote(77), 90)));

        Assert.Contains("диск полон", Assert.IsType<HistoryUnavailable>(saving.Value).Reason);
        Assert.Single(Load());
        Assert.Equal(["2"], Query("SELECT COUNT(*) FROM note_results"));
    }

    [Fact]
    public void Without_a_file_history_is_empty_and_no_file_is_created()
    {
        Assert.Empty(Load());
        Assert.False(File.Exists(Db));
    }

    [Fact]
    public void Broken_file_and_newer_version_are_left_untouched()
    {
        File.WriteAllText(Db, "это не база, а просто текст, который лежит на её месте");
        var before = File.ReadAllBytes(Db);
        Assert.IsType<HistoryUnavailable>(new SqlitePracticeHistory(_home).Save(Record(Evening, "a", hits: 1)).Value);
        Assert.IsType<HistoryUnavailable>(new SqlitePracticeHistory(_home).Load().Value);
        Assert.Equal(before, File.ReadAllBytes(Db));

        File.Delete(Db);
        Query("PRAGMA user_version = 99");
        Assert.Contains("новой версией", Assert.IsType<HistoryUnavailable>(new SqlitePracticeHistory(_home).Save(Record(Evening, "a", hits: 1)).Value).Reason);
    }

    private void Save(PracticeRecord record) => Assert.IsType<HistorySaved>(new SqlitePracticeHistory(_home).Save(record).Value);

    private IEnumerable<PastPractice> Load(string? id = null) =>
        Assert.IsType<HistoryLoaded>(new SqlitePracticeHistory(_home).Load(id).Value).Practices;

    private List<string> Query(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={Db};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(index => reader.GetValue(index))));
        }

        return rows;
    }

    private static PracticeRecord Record(DateTimeOffset at, string id, int hits, params PlayedHit[] extras)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Бит {id}\nid: {id}\ntempo: 60\ntime: 4/4\n[1]\nSD | x--- ---- x--- ---- |", id).Value).Lesson;
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), tick => lesson.TimeOf(0, tick, 60));
        foreach (var note in score.Notes.Take(hits))
        {
            score = score.Strike(new PlayedHit(note.At + TimeSpan.FromMilliseconds(60), note.Tick, new KnownPad(new Pad(Drum.Snare)), 100));
        }

        score = score.Settle(TimeSpan.FromMinutes(1)) with { Extras = [.. extras] };
        return new PracticeRecord(at, lesson, new LoopedBars(0, 1, 0, null), HitWindows.Of(HitLevel.Beginner), true, [new PassResult(0, 60, true, false, score)]);
    }
}
