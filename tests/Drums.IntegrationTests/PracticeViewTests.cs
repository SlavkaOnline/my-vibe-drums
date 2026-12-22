using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Drums.Tui;

namespace Drums.IntegrationTests;

/// <summary>Кадры экрана урока. При 60 четвертях в минуту четверть длится секунду.</summary>
public sealed class PracticeViewTests
{
    private const string Beat = "[1-3]\nHH | xxxx xxxo |\nSD | --x- --X- |\nBD | x--- x--- |";

    [Fact]
    public void Frame_with_notes_cursor_and_results()
    {
        var frame = Render(Beat, tick: 14, score => score
            .Strike(Hit(0, Drum.HiHat))
            .Strike(Hit(-50, Drum.Kick))
            .Strike(Hit(560, Drum.HiHat))
            .Strike(Hit(750, Drum.Crash))
            .Strike(Hit(1000, Drum.HiHat))
            .Settle(TimeSpan.FromMilliseconds(1100)));

        Assert.Equal(
            """
            Т                                                                    такт 1 из 3
            темп 60 (100%)  уровень: новичок  сейчас: 67%
                        1          ▼                  ○
                                                  >
                          ┍━━━┯━━━┯━━━┑   ┍━━━┯━━━┯━━━┑
                          │   │   │   │   │   │   │   │
            Крэш          │   │ + │   │   │   │   │   │
            Хай-хэт       x✓  x›  x✓  x   x   x   x   x
            Райд     ───│─────────┼───────────────┼───────
            Том 1       │         │               │
            Том 2    4──│─────────┼───────────────┼───────
            Малый       │         ●✗              ●
                     ───│─────────────────────────────────
            Том 3       │
                     4──│─────────────────────────────────
            Бочка       │ ●‹      ξ       ●       ξ
                     ───│─┼───────────────┼───────────────
            Педаль        │               │

                          1   и   2   и   3   и   4   и
            Пропуск: Малый
            """.ReplaceLineEndings("\n"),
            FirstBar(frame));
    }

    [Theory]
    [InlineData(0, '✓', Tone.Good)]
    [InlineData(60, '›', Tone.Warning)]
    [InlineData(-60, '‹', Tone.Warning)]
    [InlineData(500, '✗', Tone.Bad)]
    public void Result_is_shown_by_both_sign_and_color(int delta, char sign, Tone tone)
    {
        var canvas = Canvas("[1]\nSD | x--- ---- |", 80, 23, 0, score => score.Strike(Hit(delta, Drum.Snare)).Settle(TimeSpan.FromSeconds(3)));

        var (x, y) = Find(canvas, '●');
        Assert.Equal(sign, canvas[x + 1, y]);
        Assert.Equal(tone, canvas.ToneAt(x, y));
    }

    [Fact]
    public void Current_bar_is_on_the_left_and_the_next_is_visible()
    {
        var frame = Render(Beat, tick: 40);

        Assert.Contains("такт 1 из 3", frame);
        Assert.Contains(" 1 ", frame.Split('\n')[2]);
        Assert.Contains(" 2 ", frame.Split('\n')[2]);
        Assert.StartsWith("            2", Render(Beat, tick: 49).Split('\n')[2]);
    }

    [Fact]
    public void Tall_window_alternates_two_systems()
    {
        const string bars = "[1-6]\nSD | xxxx xxxx |";
        static (string Top, string Bottom) Numbers(CellCanvas canvas) =>
            (canvas.ToString().Split('\n')[2].Trim(' ', '▼'), canvas.ToString().Split('\n')[2 + ScoreView.SystemHeight].Trim(' ', '▼'));

        var first = Numbers(Canvas(bars, 90, 45, 0));
        var second = Numbers(Canvas(bars, 90, 45, 2 * 48));

        Assert.StartsWith("1", first.Top);
        Assert.StartsWith("3", first.Bottom);
        Assert.StartsWith("5", second.Top);
        Assert.StartsWith("3", second.Bottom);
    }

    [Theory]
    [InlineData(80, 23)]
    [InlineData(90, 45)]
    public void Loop_shows_only_looped_bars_and_the_first_again_after_the_last(int width, int height)
    {
        var lesson = Parse("[1-6]\nSD | xxxx xxxx |");
        var plan = PracticePlan.For(lesson, AppSettings.Default) with { IsLoop = true, FromBar = 2, ToBar = 4 };
        var run = new PracticeSnapshot(lesson, 60, new PlayingLesson(), 3 * 48, 48, Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), _ => TimeSpan.Zero));
        var rows = new PracticeView(lesson, ScoreGlyphs.Unicode)
            .Render(new(lesson, plan, true, [], run, null), width, height).ToString().Split('\n');

        var numbers = new[] { rows[2], height > 40 ? rows[2 + ScoreView.SystemHeight] : "" }
            .SelectMany(row => row.Split([' ', '▼'], StringSplitOptions.RemoveEmptyEntries)).Order();
        Assert.Equal(height > 40 ? ["2", "3", "4"] : ["2", "4"], numbers);
    }

    [Fact]
    public void Second_crash_has_its_own_row_only_when_the_lesson_uses_it()
    {
        var frame = Render("[1]\nC2 | x--- ---- |\nCR | ---- x--- |", tick: 47).Split('\n');

        Assert.Matches("^Крэш 2 +x", frame[5]);
        Assert.Matches("^Крэш  .*x", frame[6]);
        Assert.DoesNotContain("Крэш 2", Render(Beat, tick: 0));
    }

    [Theory]
    [InlineData(25, 45, "Бочка и малый: вместе 1 из 2, бочка позже на 35 мс")]
    [InlineData(-40, -40, "Бочка и малый: вместе 0 из 2, бочка раньше на 40 мс")]
    [InlineData(5, -5, "Бочка и малый: вместе 2 из 2, ровно")]
    [InlineData(40, -40, "Бочка и малый: вместе 0 из 2, расходятся в обе стороны")]
    public void Outcome_tells_how_the_foot_goes_with_the_hand(int first, int second, string expected)
    {
        var lesson = Parse("[1]\nSD | x-x- ---- |\nBD | x-x- ---- |");
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), place => lesson.TimeOf(0, place, 60))
            .Strike(Hit(0, Drum.Snare)).Strike(Hit(first, Drum.Kick)).Strike(Hit(1000, Drum.Snare)).Strike(Hit(1000 + second, Drum.Kick));
        var pass = new PassResult(0, 60, true, false, score);
        var run = new PracticeSnapshot(lesson, 60, new Finished(true), 48, 0, score) { Passes = [pass] };
        var outcome = new PracticeOutcome(PracticeReport.Of(lesson.Time, [pass]), null, null);

        string Frame(PracticePlan plan) => new PracticeView(lesson, ScoreGlyphs.Unicode)
            .Render(new(lesson, plan, true, [], run, null) { Outcome = outcome, ShowsOutcome = true }, 80, 23).ToString();

        var plan = PracticePlan.For(lesson, AppSettings.Default);
        Assert.Contains(expected, Frame(plan));
        Assert.DoesNotContain("вместе", Frame(plan with { Waits = true }));
    }

    [Fact]
    public void Picked_bars_are_highlighted_among_the_others()
    {
        var lesson = Parse("[1-4]\nSD | x--- ---- |");
        var plan = PracticePlan.For(lesson, AppSettings.Default) with { IsLoop = true, FromBar = 2, ToBar = 3 };

        var canvas = new PracticeView(lesson, ScoreGlyphs.Unicode).Render(new(lesson, plan, true, [], null, null), 200, 23);

        var numbers = Enumerable.Range(0, canvas.Width).Where(x => char.IsDigit(canvas[x, 2])).ToList();
        Assert.Equal(["2", "3", "4"], numbers.Select(x => $"{canvas[x, 2]}"));
        Assert.Equal([true, true, false], numbers.Select(x => canvas.IsLitAt(x, 2)));
        Assert.EndsWith("повтор 2-3", canvas.ToString().Split('\n')[1]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Hints_fit_the_narrowest_window(bool isPicked, bool waits)
    {
        var lesson = Parse("[1-4]\nSD | x--- ---- |");
        var plan = PracticePlan.For(lesson, AppSettings.Default) with { IsLoop = isPicked, Waits = waits };

        var last = new PracticeView(lesson, ScoreGlyphs.Unicode).Render(new(lesson, plan, true, [], null, null), 76, 23).ToString().Split('\n')[^1];

        Assert.Contains("Esc - ", last);
        Assert.Matches("(выйти|весь урок)$", last);
    }

    [Fact]
    public void Success_is_visible_while_playing()
    {
        var lesson = Parse("[1]\nSD | x-x- x-x- |");
        var start = Score.Start(lesson, HitWindows.Of(HitLevel.FirstSteps), place => lesson.TimeOf(0, place, 120));
        var plan = PracticePlan.For(lesson, AppSettings.Default) with { IsLoop = true, Level = HitLevel.FirstSteps };
        var half = start.Strike(Hit(0, Drum.Snare)).Settle(TimeSpan.FromMilliseconds(700));
        var full = start.Strike(Hit(0, Drum.Snare)).Strike(Hit(500, Drum.Snare)).Strike(Hit(1000, Drum.Snare)).Strike(Hit(1500, Drum.Snare));
        string Header(Score now, params PassResult[] passes) => new PracticeView(lesson, ScoreGlyphs.Unicode)
            .Render(new(lesson, plan, true, [], new PracticeSnapshot(lesson, 120, new PlayingLesson(), 6, 0, now) { Pass = passes.Length, Passes = [.. passes] }, null), 80, 23)
            .ToString().Split('\n')[1];

        Assert.EndsWith("повтор 1-1", Header(start));
        Assert.EndsWith("сейчас: 50%", Header(half));
        Assert.EndsWith("прошлый проход: 100%", Header(start, new PassResult(0, 120, true, false, full)));
        Assert.EndsWith("прошлый проход: 100%  сейчас: 50%", Header(half, new PassResult(0, 120, true, false, full)));
    }

    [Fact]
    public void Loop_summary_reports_the_seam()
    {
        var lesson = Parse("[1]\nSD | x--- ---- |\nFT | ---- ---x |");
        PassResult Pass(int number, double firstMs) => new(number, 60 + (5 * number), true, number > 0, Score
            .Start(lesson, HitWindows.Of(HitLevel.Beginner), place => lesson.TimeOf(0, place, 60))
            .Strike(Hit(firstMs, Drum.Snare)).Strike(Hit(3500, Drum.FloorTom)));
        var passes = ImmutableList.Create(Pass(0, 0), Pass(1, 0), Pass(2, 60));
        var run = new PracticeSnapshot(lesson, 70, new Finished(true), 48, 0, passes[2].Score) { Pass = 2, Passes = passes };
        var plan = PracticePlan.For(lesson, AppSettings.Default) with { IsLoop = true };

        var frame = new PracticeView(lesson, ScoreGlyphs.Unicode).Render(new(lesson, plan, true, [], run, null), 80, 23).ToString();

        Assert.Contains("Переход к началу: чисто 1 из 2, пауза перед первой долей 30 мс", frame);
        Assert.Contains("Проходов 3, темп 60-70, удачность 100%, ритм 83%", frame);
    }

    [Fact]
    public void Without_legend_only_notes_remain()
    {
        var frame = Canvas(Beat, 80, 23, 0, legend: false).ToString();

        Assert.DoesNotContain("Хай-хэт ", frame);
        Assert.Contains("●", frame);
    }

    [Theory]
    [InlineData(50, 23)]
    [InlineData(80, 20)]
    public void Small_window_names_the_required_size(int width, int height)
    {
        var frame = Canvas(Beat, width, height, 0).ToString();

        Assert.Contains("Нужно окно 76x23", frame);
        Assert.DoesNotContain("●", frame);
    }

    [Fact]
    public void Without_Unicode_the_frame_uses_plain_symbols()
    {
        var lesson = Parse(Beat);
        var frame = new PracticeView(lesson, ScoreGlyphs.Ascii).Render(State(lesson, null, true), 80, 22 + 1).ToString();

        Assert.All(frame.Split('\n').Skip(2).Take(ScoreView.SystemHeight).SelectMany(row => row), symbol =>
            Assert.True(symbol < 128 || symbol is >= 'А' and <= 'я', $"лишний символ {symbol}"));
    }

    /// <summary>Заголовок, первый такт и сообщение под нотами.</summary>
    private static string FirstBar(string frame) =>
        string.Join('\n', frame.Split('\n').Take(21).Select((row, index) => index is 0 or 1 or 20 ? row : row[..Math.Min(row.Length, 46)].TrimEnd()));

    private static string Render(string bars, double tick, Func<Score, Score>? play = null) => Canvas(bars, 80, 23, tick, play).ToString();

    private static CellCanvas Canvas(string bars, int width, int height, double tick, Func<Score, Score>? play = null, bool legend = true)
    {
        var lesson = Parse(bars);
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), place => lesson.TimeOf(0, place, 60));
        var run = new PracticeSnapshot(lesson, 60, new PlayingLesson(), tick, 0, play?.Invoke(score) ?? score);
        return new PracticeView(lesson, ScoreGlyphs.Unicode).Render(State(lesson, run, legend), width, height);
    }

    private static PracticeState State(Lesson lesson, PracticeSnapshot? run, bool legend) =>
        new(lesson, PracticePlan.For(lesson, AppSettings.Default), legend, [], run, null);

    private static Lesson Parse(string bars) =>
        Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 4/4\ngrid: 8\n{bars}", "t").Value).Lesson;

    private static PlayedHit Hit(double ms, Drum drum) => new(TimeSpan.FromMilliseconds(ms), ms * 12 / 1000, new KnownPad(new Pad(drum)), 100);

    private static (int X, int Y) Find(CellCanvas canvas, char symbol) =>
        (from y in Enumerable.Range(0, canvas.Height) from x in Enumerable.Range(0, canvas.Width) where canvas[x, y] == symbol select (x, y)).First();
}
