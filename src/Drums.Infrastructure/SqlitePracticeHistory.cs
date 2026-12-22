using Dapper;
using Drums.App;
using Drums.Core;
using Microsoft.Data.Sqlite;

namespace Drums.Infrastructure;

/// <summary>История в файле stats.db. Файл появляется с первой сохранённой тренировкой.</summary>
public sealed class SqlitePracticeHistory(string home) : IPracticeHistory
{
    private const int Version = 1;

    private const string Schema = """
        CREATE TABLE sessions (
            id INTEGER PRIMARY KEY, at_ms INTEGER NOT NULL, lesson_id TEXT NOT NULL, title TEXT NOT NULL, content_hash TEXT NOT NULL,
            mode TEXT NOT NULL, from_bar INTEGER NOT NULL, to_bar INTEGER NOT NULL,
            perfect_ms REAL NOT NULL, good_ms REAL NOT NULL, is_complete INTEGER NOT NULL);
        CREATE INDEX sessions_by_lesson ON sessions (lesson_id, at_ms);
        CREATE TABLE passes (
            session_id INTEGER NOT NULL REFERENCES sessions (id) ON DELETE CASCADE, number INTEGER NOT NULL, tempo INTEGER NOT NULL,
            is_complete INTEGER NOT NULL, is_joined INTEGER NOT NULL,
            notes INTEGER NOT NULL, hits INTEGER NOT NULL, perfect INTEGER NOT NULL, extras INTEGER NOT NULL,
            PRIMARY KEY (session_id, number)) WITHOUT ROWID;
        CREATE TABLE note_results (
            session_id INTEGER NOT NULL REFERENCES sessions (id) ON DELETE CASCADE, pass INTEGER NOT NULL, bar INTEGER NOT NULL, tick INTEGER NOT NULL,
            drum TEXT NOT NULL, zone TEXT NOT NULL, opening TEXT NOT NULL, result TEXT NOT NULL,
            timing TEXT, delta_ms REAL, velocity INTEGER, other_zone INTEGER,
            played_drum TEXT, played_zone TEXT, played_opening TEXT, played_note INTEGER);
        CREATE INDEX note_results_by_session ON note_results (session_id);
        CREATE TABLE extra_hits (
            session_id INTEGER NOT NULL REFERENCES sessions (id) ON DELETE CASCADE, pass INTEGER NOT NULL, bar INTEGER NOT NULL, tick REAL NOT NULL,
            drum TEXT, zone TEXT, opening TEXT, note INTEGER, velocity INTEGER NOT NULL);
        CREATE INDEX extra_hits_by_session ON extra_hits (session_id);
        """;

    private readonly string _path = Path.Combine(home, "stats.db");

    public HistorySaving Save(PracticeRecord record)
    {
        try
        {
            Directory.CreateDirectory(home);
            using var connection = Open(SqliteOpenMode.ReadWriteCreate);
            using var transaction = connection.BeginTransaction();
            var version = VersionOf(connection);
            if (version > Version)
            {
                return Newer();
            }

            if (version == 0)
            {
                connection.Execute($"{Schema} PRAGMA user_version = {Version};", transaction: transaction);
            }

            Write(connection, transaction, record);
            transaction.Commit();
            return new HistorySaved();
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new HistoryUnavailable(error.Message);
        }
    }

    public HistoryResult Load(string? lessonId = null)
    {
        if (!File.Exists(_path))
        {
            return new HistoryLoaded([]);
        }

        try
        {
            using var connection = Open(SqliteOpenMode.ReadOnly);
            var version = VersionOf(connection);
            if (version is 0 or > Version)
            {
                return version == 0 ? new HistoryLoaded([]) : Newer();
            }

            var rows = connection.Query<SessionRow>("""
                SELECT s.at_ms AS AtMs, s.lesson_id AS LessonId, s.title AS Title, s.content_hash AS ContentHash, s.mode AS Mode,
                    s.from_bar AS FromBar, s.to_bar AS ToBar, s.is_complete AS IsComplete,
                    COUNT(*) AS Passes, MIN(p.tempo) AS MinTempo, MAX(p.tempo) AS MaxTempo,
                    SUM(p.notes) AS Notes, SUM(p.hits) AS Hits, SUM(p.perfect) AS Perfect, SUM(p.extras) AS Extras
                FROM sessions s JOIN passes p ON p.session_id = s.id
                WHERE @lessonId IS NULL OR s.lesson_id = @lessonId
                GROUP BY s.id ORDER BY s.at_ms DESC, s.id DESC
                """, new { lessonId });
            return new HistoryLoaded([.. rows.Select(row => row.ToPractice())]);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new HistoryUnavailable(error.Message);
        }
    }

    private static HistoryUnavailable Newer() => new("файл stats.db создан более новой версией приложения");

    private static long VersionOf(SqliteConnection connection) => connection.ExecuteScalar<long>("PRAGMA user_version");

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void Write(SqliteConnection connection, SqliteTransaction transaction, PracticeRecord record)
    {
        var past = PastPractice.Of(record);
        var session = connection.ExecuteScalar<long>("""
            INSERT INTO sessions (at_ms, lesson_id, title, content_hash, mode, from_bar, to_bar, perfect_ms, good_ms, is_complete)
            VALUES (@AtMs, @LessonId, @Title, @ContentHash, @Mode, @FromBar, @ToBar, @PerfectMs, @GoodMs, @IsComplete)
            RETURNING id
            """, new
        {
            AtMs = record.At.ToUnixTimeMilliseconds(),
            past.LessonId,
            past.Title,
            past.ContentHash,
            Mode = SessionRow.ModeOf(past.Kind),
            past.FromBar,
            past.ToBar,
            PerfectMs = record.Windows.Perfect.TotalMilliseconds,
            GoodMs = record.Windows.Good.TotalMilliseconds,
            past.IsComplete,
        }, transaction);

        connection.Execute("""
            INSERT INTO passes (session_id, number, tempo, is_complete, is_joined, notes, hits, perfect, extras)
            VALUES (@session, @Number, @Tempo, @IsComplete, @IsJoined, @Notes, @Hits, @Perfect, @Extras)
            """, record.Passes.Select(pass => new
        {
            session,
            pass.Number,
            pass.Tempo,
            pass.IsComplete,
            pass.IsJoined,
            pass.Summary.Notes,
            pass.Summary.Hits,
            pass.Summary.Perfect,
            pass.Summary.Extras,
        }), transaction);

        var barTicks = record.Lesson.Time.BarTicks;
        connection.Execute("""
            INSERT INTO note_results (session_id, pass, bar, tick, drum, zone, opening, result, timing, delta_ms, velocity, other_zone,
                played_drum, played_zone, played_opening, played_note)
            VALUES (@session, @Pass, @Bar, @Tick, @Drum, @Zone, @Opening, @Result, @Timing, @DeltaMs, @Velocity, @OtherZone,
                @PlayedDrum, @PlayedZone, @PlayedOpening, @PlayedNote)
            """, record.Passes.SelectMany(pass => pass.Score.Notes.Where(note => note.Result is not Pending).Select(note =>
        {
            var row = ResultRow.Of(note.Result);
            return new
            {
                session,
                Pass = pass.Number,
                Bar = note.Tick / barTicks,
                Tick = note.Tick % barTicks,
                Drum = $"{note.Note.Pad.Drum}",
                Zone = $"{note.Note.Pad.Zone}",
                Opening = $"{note.Note.Pad.Opening}",
                row.Result,
                Timing = row.Timing?.ToString(),
                DeltaMs = row.Delta?.TotalMilliseconds,
                row.Velocity,
                row.OtherZone,
                PlayedDrum = PadOf(row.Played)?.Drum.ToString(),
                PlayedZone = PadOf(row.Played)?.Zone.ToString(),
                PlayedOpening = PadOf(row.Played)?.Opening.ToString(),
                PlayedNote = NoteOf(row.Played),
            };
        })), transaction);

        connection.Execute("""
            INSERT INTO extra_hits (session_id, pass, bar, tick, drum, zone, opening, note, velocity)
            VALUES (@session, @Pass, @Bar, @Tick, @Drum, @Zone, @Opening, @Note, @Velocity)
            """, record.Passes.SelectMany(pass => pass.Score.Extras.Select(extra =>
        {
            var bar = Math.Max(0, (int)(extra.Tick / barTicks));
            return new
            {
                session,
                Pass = pass.Number,
                Bar = bar,
                Tick = extra.Tick - (bar * barTicks),
                Drum = PadOf(extra.Pad)?.Drum.ToString(),
                Zone = PadOf(extra.Pad)?.Zone.ToString(),
                Opening = PadOf(extra.Pad)?.Opening.ToString(),
                Note = NoteOf(extra.Pad),
                extra.Velocity,
            };
        })), transaction);
    }

    private static Pad? PadOf(Recognition? played) => played is KnownPad known ? known.Pad : null;

    private static int? NoteOf(Recognition? played) => played is UnknownNote unknown ? unknown.Note : null;

    private sealed record ResultRow(string Result, Timing? Timing = null, TimeSpan? Delta = null, int? Velocity = null, bool? OtherZone = null, Recognition? Played = null)
    {
        public static ResultRow Of(NoteResult result) => result switch
        {
            NoteHit hit => new("Hit", hit.Timing, hit.Delta, hit.Velocity, hit.OtherZone),
            WrongZone wrong => new(nameof(WrongZone), Delta: wrong.Delta, Played: new KnownPad(wrong.Played)),
            WrongOpening wrong => new(nameof(WrongOpening), Delta: wrong.Delta, Played: new KnownPad(wrong.Played)),
            WrongDrum wrong => new(nameof(WrongDrum), Delta: wrong.Delta, Played: wrong.Played),
            Missed => new(nameof(Missed)),
            Pending => new(nameof(Pending)),
        };
    }

    private sealed class SessionRow
    {
        private const string Loop = "loop";
        private const string Wait = "wait";

        public static string ModeOf(PracticeKind kind) => kind switch { PracticeKind.Loop => Loop, PracticeKind.Wait => Wait, _ => "whole" };

        public long AtMs { get; init; }
        public string LessonId { get; init; } = "";
        public string Title { get; init; } = "";
        public string ContentHash { get; init; } = "";
        public string Mode { get; init; } = "";
        public int FromBar { get; init; }
        public int ToBar { get; init; }
        public bool IsComplete { get; init; }
        public int Passes { get; init; }
        public int MinTempo { get; init; }
        public int MaxTempo { get; init; }
        public int Notes { get; init; }
        public int Hits { get; init; }
        public int Perfect { get; init; }
        public int Extras { get; init; }

        public PastPractice ToPractice() => new(
            DateTimeOffset.FromUnixTimeMilliseconds(AtMs), LessonId, Title, ContentHash, Mode switch { Loop => PracticeKind.Loop, Wait => PracticeKind.Wait, _ => PracticeKind.Whole }, FromBar, ToBar, IsComplete,
            Passes, MinTempo, MaxTempo, Notes, Hits, Perfect, Extras);
    }
}
