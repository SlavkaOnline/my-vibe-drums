using Drums.App;
using Drums.Core;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class PracticeSessionTests
{
    private const int Snare = 38;
    private const int Crash = 49;
    private static readonly DrumKit Kit = DrumKit.Empty.Assign(new(Drum.Snare), [Snare]).Assign(new(Drum.Crash), [Crash]);
    private readonly ManualClock _clock = new();
    private readonly ScriptedDrumInput _input;
    private readonly RecordingClickOutput _clicks;

    public PracticeSessionTests()
    {
        _input = new ScriptedDrumInput(_clock);
        _clicks = new RecordingClickOutput(_clock);
    }

    [Fact]
    public void Урок_идёт_после_отсчёта_и_завершается_сам()
    {
        var session = Start();
        Assert.IsType<CountingIn>(session.Snapshot.Stage.Value);

        Until(session, NoteAt(session, 0) + Ms(1));
        Assert.IsType<PlayingLesson>(session.Snapshot.Stage.Value);
        Assert.Equal(4, _clicks.Clicks.Count(click => click.At < NoteAt(session, 0)));

        PlayAll(session, from: 0);
        Until(session, _clock.Now + TimeSpan.FromSeconds(2));

        Assert.Equal(new Finished(Complete: true), session.Snapshot.Stage.Value);
        Assert.Equal(100, Summary(session).SuccessPercent);
    }

    [Fact]
    public void На_отсчёте_считается_только_ранняя_первая_нота()
    {
        var session = Start();
        Until(session, NoteAt(session, 0) - Ms(900));
        _input.Strike(Crash);
        Until(session, NoteAt(session, 0) - Ms(50));
        _input.Strike(Snare);
        Until(session, NoteAt(session, 0));

        Assert.Equal(Timing.Early, Assert.IsType<NoteHit>(session.Snapshot.Score.Notes[0].Result.Value).Timing);
        Assert.Empty(session.Snapshot.Score.Extras);
    }

    [Fact]
    public void Поправка_задержки_вычитается_из_времени_удара()
    {
        var session = Start(latencyMs: 60);
        Until(session, NoteAt(session, 0) + Ms(60));
        _input.Strike(Snare);
        Until(session, _clock.Now + Ms(10));

        Assert.Equal(0, Assert.IsType<NoteHit>(session.Snapshot.Score.Notes[0].Result.Value).Delta.TotalMilliseconds, 1);
    }

    [Fact]
    public void После_паузы_прерванный_такт_играется_заново_а_прошлый_остаётся()
    {
        var session = Start();
        PlayAll(session, from: 0, count: 5);
        Until(session, NoteAt(session, 5) + Ms(200));
        session.Pause();

        Assert.Equal(new Paused(null), session.Snapshot.Stage.Value);
        Assert.Equal(48, session.Snapshot.Tick);
        Assert.Equal(4, Summary(session).Hits);
        Assert.Equal(4, Summary(session).Notes);

        _clock.Advance(TimeSpan.FromMinutes(1));
        _input.Strike(Crash);
        session.Resume();
        Assert.IsType<CountingIn>(session.Snapshot.Stage.Value);
        Assert.InRange((NoteAt(session, 4) - _clock.Now).TotalSeconds, 4, 4.5);

        PlayAll(session, from: 4);
        Until(session, _clock.Now + TimeSpan.FromSeconds(2));
        Assert.Equal(new Finished(Complete: true), session.Snapshot.Stage.Value);
        Assert.Equal(100, Summary(session).SuccessPercent);
    }

    [Fact]
    public void Остановка_не_считает_не_наступившие_ноты_пропущенными()
    {
        var session = Start();
        PlayAll(session, from: 0, count: 2);
        Until(session, NoteAt(session, 2) + Ms(500));
        session.Stop();

        Assert.Equal(new Finished(Complete: false), session.Snapshot.Stage.Value);
        Assert.Equal(3, Summary(session).Notes);
        Assert.Equal(2, Summary(session).Hits);
        Assert.All(_clicks.Clicks, click => Assert.True(click.At <= _clock.Now));
    }

    [Fact]
    public void Отключение_установки_ставит_на_паузу_а_новое_соединение_продолжает()
    {
        var session = Start();
        PlayAll(session, from: 0, count: 1);
        _input.Unplug();
        Until(session, _clock.Now + Ms(100));
        Assert.NotNull(Assert.IsType<Paused>(session.Snapshot.Stage.Value).Problem);
        Assert.Equal(0, Summary(session).Notes);

        session.Resume();
        Assert.IsType<Paused>(session.Snapshot.Stage.Value);

        session.Resume(new ScriptedDrumInput(_clock));
        Assert.IsType<CountingIn>(session.Snapshot.Stage.Value);
    }

    [Fact]
    public void Пропавший_клик_ставит_на_паузу()
    {
        var session = Start();
        _clicks.Problem = "выход пропал";
        Until(session, _clock.Now + Ms(20));

        Assert.Equal(new Paused("выход пропал"), session.Snapshot.Stage.Value);
    }

    [Fact]
    public void Клик_вернувшийся_от_модуля_не_лишний_удар()
    {
        var session = Start(new ModuleClick("модуль", new ModuleNote(10, Crash, 110)));
        Until(session, NoteAt(session, 1) + Ms(5));
        _input.Strike(Crash);
        Until(session, _clock.Now + Ms(200));
        Assert.Empty(session.Snapshot.Score.Extras);

        _input.Strike(Crash);
        Until(session, _clock.Now + Ms(5));
        Assert.Single(session.Snapshot.Score.Extras);
    }

    [Fact]
    public void Калибровка_находит_задержку_под_клик()
    {
        var settings = AppSettings.Default with { Device = "Установка" };
        using var desk = new CalibrationDesk(_clock, _input, new StubClickOutputs(_clock, "Установка"), new StubModule(), settings);
        desk.Press(CalibrationKey.Toggle);
        _clock.Advance(Ms(150 + 45));
        for (var i = 0; i < 20; i++)
        {
            _input.Strike(Snare);
            desk.Refresh();
            _clock.Advance(Ms(750));
        }

        Assert.False(desk.State.IsPlaying);
        desk.Press(CalibrationKey.Accept);
        Assert.Equal(45, desk.Settings.LatencyMs("Установка"));
        Assert.Equal(0, desk.Settings.LatencyMs("MIDI"));
    }

    [Fact]
    public void Повтор_идёт_без_остановки_и_каждый_проход_оценён_отдельно()
    {
        var session = Loop(passes: 3);
        var start = NoteAt(session, 4);
        Strike(session, start, [0, 1000, 2000, 3000, 4000, 5000, 8000, 9000, 10000, 11000]);
        Until(session, start + Ms(11500));

        var end = session.Snapshot;
        Assert.Equal(new Finished(Complete: true), end.Stage.Value);
        Assert.Equal([100, 50, 100], end.Passes.Select(pass => pass.Summary.SuccessPercent));
        Assert.Equal(16, _clicks.Clicks.Count);
        Assert.All(end.Score.Notes.Take(4), note => Assert.IsType<Pending>(note.Result.Value));
    }

    [Fact]
    public void Ранний_удар_на_стыке_относится_к_новому_проходу()
    {
        var session = Loop(passes: 2);
        var start = NoteAt(session, 4);
        Strike(session, start, [0, 1000, 2000, 3000, 3950]);
        Until(session, start + Ms(4010));

        var now = session.Snapshot;
        Assert.Equal((1, 48), (now.Pass, (int)now.Tick));
        Assert.Equal(100, Assert.Single(now.Passes).Summary.SuccessPercent);
        Assert.Equal(Timing.Early, Assert.IsType<NoteHit>(now.Score.Notes[4].Result.Value).Timing);
    }

    [Fact]
    public void Темп_растёт_с_начала_прохода_до_верхней_границы()
    {
        var session = Loop(passes: 5, new TempoRamp(new(Step: 30, Percent: 80, InRow: 1), 60, 100));
        var start = NoteAt(session, 4);

        // 60, затем 90 и дважды предел 100: доли по 1000, 667 и 600 мс.
        double[] passes = [0, 4000, 4000 + (240000 / 90.0), 6400 + (240000 / 90.0), 8800 + (240000 / 90.0)];
        double[] beats = [1000, 60000 / 90.0, 600, 600, 600];
        Strike(session, start, [.. passes.Zip(beats, (at, beat) => Enumerable.Range(0, 4).Select(index => at + (index * beat))).SelectMany(at => at)]);
        Until(session, _clock.Now + Ms(500));

        var end = session.Snapshot;
        Assert.Equal([60, 90, 100, 100, 100], end.Passes.Select(pass => pass.Tempo));
        Assert.All(end.Passes, pass => Assert.Equal(100, pass.Summary.RhythmPercent));
        Assert.Equal(0, end.Passes.Max(pass => pass.Summary.MeanDelta.Duration().TotalMilliseconds), 1);

        // Клик идёт вместе с нотами.
        Assert.Contains(_clicks.Clicks, click => (click.At - start - Ms(4000 + (60000 / 90.0))).Duration() < Ms(1));
    }

    [Fact]
    public void Темп_падает_после_двух_неудач_подряд_но_не_ниже_границы()
    {
        var session = Loop(passes: 6, new TempoRamp(new(Step: 20, Percent: 80, InRow: 2), 45, 100));
        Until(session, _clock.Now + TimeSpan.FromSeconds(40));

        Assert.Equal([60, 60, 45, 45, 45, 45], session.Snapshot.Passes.Select(pass => pass.Tempo));
    }

    [Fact]
    public void Пауза_в_повторе_сохраняет_прошлые_проходы_и_начинает_такт_заново()
    {
        var session = Loop(passes: 3);
        var start = NoteAt(session, 4);
        Strike(session, start, [0, 1000, 2000, 3000, 4000]);
        Until(session, start + Ms(4500));
        session.Pause();
        Assert.Equal((1, 48.0, 1), (session.Snapshot.Pass, session.Snapshot.Tick, session.Snapshot.Passes.Count));

        session.Resume();
        var again = NoteAt(session, 4);
        Strike(session, again, [0, 1000, 2000, 3000, 4000, 5000, 6000, 7000]);
        Until(session, again + Ms(7500));

        var end = session.Snapshot;
        Assert.Equal([100, 100, 100], end.Passes.Select(pass => pass.Summary.SuccessPercent));

        // Второй проход начался с отсчёта, поэтому переход был только один.
        Assert.Equal(new SeamSummary(1, 1, TimeSpan.Zero), SeamSummary.Of(end.Passes) with { MeanGap = TimeSpan.Zero });
    }

    [Fact]
    public void Остановка_повтора_сохраняет_начатый_проход_как_неполный()
    {
        var session = Loop(passes: 0);
        var start = NoteAt(session, 4);
        Strike(session, start, [0, 1000, 2000, 3000, 4000]);
        Until(session, start + Ms(4500));
        session.Stop();

        Assert.Equal([true, false], session.Snapshot.Passes.Select(pass => pass.IsComplete));
        Assert.Equal((1, 1), (session.Snapshot.Passes[1].Summary.Notes, session.Snapshot.Passes[1].Summary.Hits));
    }

    private void Strike(PracticeSession session, TimeSpan start, double[] at)
    {
        foreach (var ms in at)
        {
            Until(session, start + Ms(ms));
            _input.Strike(Snare);
        }

        Until(session, _clock.Now + Ms(5));
    }

    /// <summary>Повторяет второй такт из двух.</summary>
    private PracticeSession Loop(int passes, TempoRamp? ramp = null) => Start(mode: new LoopedBars(1, 2, passes, ramp));

    private PracticeSession Start(ClickTarget? target = null, int latencyMs = 0, PracticeMode? mode = null)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse(
            "title: Т\ntempo: 60\ntime: 4/4\n[1-2]\nSD | x--- x--- x--- x--- |", "t").Value).Lesson;
        return new PracticeSession(_clock, _input, new EchoTracker(_clicks, target ?? new AudioClick("звук")), lesson, new PracticeOptions(
            60, HitWindows.Of(HitLevel.Beginner), MetronomeSettings.Default, Ms(latencyMs), Kit, FilterSettings.Default)
        {
            Mode = mode ?? new WholeLesson(),
        });
    }

    private void PlayAll(PracticeSession session, int from, int count = int.MaxValue)
    {
        foreach (var note in session.Snapshot.Score.Notes.Skip(from).Take(count).ToList())
        {
            Until(session, note.At);
            _input.Strike(Snare);
        }

        Until(session, _clock.Now + Ms(5));
    }

    private void Until(PracticeSession session, TimeSpan time)
    {
        while (_clock.Now < time)
        {
            _clock.Advance(TimeSpan.FromTicks(Math.Min(Ms(5).Ticks, (time - _clock.Now).Ticks)));
            session.Pump();
        }
    }

    private static TimeSpan NoteAt(PracticeSession session, int index) => session.Snapshot.Score.Notes[index].At;

    private static ScoreSummary Summary(PracticeSession session) => ScoreSummary.Of(session.Snapshot.Score);

    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
}
