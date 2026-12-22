using Drums.Core;

namespace Drums.App;

/// <param name="Latency">Насколько слышимый клик и удары запаздывают относительно часов приложения.</param>
public sealed record PracticeOptions(
    int Tempo,
    HitWindows Windows,
    MetronomeSettings Click,
    TimeSpan Latency,
    DrumKit Kit,
    FilterSettings Filter,
    Muting? Muting = null);

public sealed record CountingIn;

public sealed record PlayingLesson;

/// <param name="Problem">Почему тренировка встала сама, или null, если паузу поставил игрок.</param>
public sealed record Paused(string? Problem);

/// <param name="Complete">Урок сыгран до конца.</param>
public sealed record Finished(bool Complete);

public union PracticeStage(CountingIn, PlayingLesson, Paused, Finished);

/// <param name="Tick">Музыкальное место от начала урока. На отсчёте меньше <paramref name="StartTick"/>.</param>
/// <param name="StartTick">Начало такта, с которого идёт или пойдёт игра.</param>
public sealed record PracticeSnapshot(Lesson Lesson, int Tempo, PracticeStage Stage, double Tick, int StartTick, Score Score);

/// <summary>Ведёт прохождение урока. Интерфейс даёт команды и берёт <see cref="Snapshot"/>, когда ему удобно.</summary>
public sealed class PracticeSession
{
    // Удар доходит до приложения не мгновенно, поэтому нота закрывается чуть позже своего окна.
    private static readonly TimeSpan Delivery = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(5);

    private readonly Lock _gate = new();
    private readonly IClock _clock;
    private readonly EchoTracker _output;
    private readonly Metronome _metronome;
    private readonly Lesson _lesson;
    private readonly PracticeOptions _options;

    private IDrumInput _input;
    private Timeline _timeline;
    private Score _score;
    private HitFilter _filter;
    private PracticeStage _stage = new CountingIn();
    private int _firstBar;
    private int? _pedal;
    private double _tick;

    /// <summary>Сразу начинает отсчёт. Вход и выход закрывает тот, кто их открыл.</summary>
    public PracticeSession(IClock clock, IDrumInput input, EchoTracker output, Lesson lesson, PracticeOptions options)
    {
        (_clock, _input, _output, _lesson, _options) = (clock, input, output, lesson, options);
        _metronome = new Metronome(clock, output);
        _filter = HitFilter.Start(options.Filter);
        _timeline = CountInTo(0);
        _score = Score.Start(lesson, options.Windows, tick => _timeline.TimeOf(tick));
    }

    public PracticeSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new PracticeSnapshot(_lesson, _options.Tempo, _stage, IsRunning ? TickNow : _tick, FirstTick, _score);
            }
        }
    }

    private bool IsRunning => _stage is CountingIn or PlayingLesson;

    private int FirstTick => _firstBar * _lesson.Time.BarTicks;

    private int EndTick => _lesson.Bars.Count * _lesson.Time.BarTicks;

    /// <summary>Время, которое игрок слышит: клик доходит до него с задержкой.</summary>
    private TimeSpan HeardNow => _clock.Now - _options.Latency;

    private double TickNow => Math.Min(EndTick, _timeline.TickAt(HeardNow));

    public void Pause()
    {
        lock (_gate)
        {
            Pump();
            PauseBecause(problem: null);
        }
    }

    /// <summary>Продолжает с начала прерванного такта после отсчёта.</summary>
    /// <param name="input">Новое соединение, если прежнее оборвалось.</param>
    public void Resume(IDrumInput? input = null)
    {
        lock (_gate)
        {
            if (_stage is not Paused)
            {
                return;
            }

            _input = input ?? _input;

            // Сыгранное на паузе к уроку не относится.
            while (_input.Signals.TryRead(out var signal))
            {
                Follow(signal);
            }

            if (_stage is Paused { Problem: not null } && _input.Signals.Completion.IsCompleted)
            {
                return;
            }

            _stage = new CountingIn();
            _timeline = CountInTo(_firstBar);
            _score = _score.Replay(FirstTick, tick => _timeline.TimeOf(tick));
        }
    }

    /// <summary>Заканчивает раньше времени. Не наступившие ноты пропущенными не считаются.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            Pump();
            if (_stage is not Finished)
            {
                Finish(complete: false);
            }
        }
    }

    /// <summary>Обрабатывает удары, пришедшие с прошлого вызова, и двигает урок.</summary>
    public void Pump()
    {
        lock (_gate)
        {
            if (!IsRunning)
            {
                return;
            }

            _metronome.Pump();
            while (IsRunning && _input.Signals.TryRead(out var signal))
            {
                Hear(signal);
            }

            if (!IsRunning)
            {
                return;
            }

            if (_output.Problem is { } problem)
            {
                PauseBecause(problem);
                return;
            }

            _score = _score.Settle(HeardNow - Delivery);
            var end = _score.Notes.IsEmpty ? _timeline.TimeOf(EndTick) : _score.Notes[^1].At + _options.Windows.Good;
            if (HeardNow - Delivery > end)
            {
                Finish(complete: true);
            }
            else if (TickNow >= FirstTick)
            {
                _stage = new PlayingLesson();
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested && Snapshot.Stage is not Finished)
        {
            Pump();
            await Task.Delay(Period, cancellation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private void Hear(DrumSignal signal)
    {
        Follow(signal);
        switch (signal)
        {
            case NoteStruck hit when !_output.IsEcho(hit):
                Judge(hit);
                break;
            case DeviceLost:
                PauseBecause("Установка отключена");
                break;
        }
    }

    private void Follow(DrumSignal signal)
    {
        if (signal is ControlMoved move && move.Controller == _options.Kit.Pedal?.Controller)
        {
            _pedal = move.Value;
        }
    }

    private void Judge(NoteStruck struck)
    {
        var pad = _options.Kit.Recognize(struck.Note, _pedal);
        (_filter, var verdict) = _filter.Check(struck, pad);
        if (verdict is not HitPassed)
        {
            return;
        }

        var at = struck.At - _options.Latency;
        var hit = new PlayedHit(at, _timeline.TickAt(at), pad, struck.Velocity);

        // На отсчёте можно стучать свободно, лишь бы не рядом с первыми нотами.
        if (hit.Tick >= FirstTick || _score.Expects(at))
        {
            _score = _score.Strike(hit);
        }
    }

    private void PauseBecause(string? problem)
    {
        if (!IsRunning)
        {
            return;
        }

        // Ноты прошлых тактов уже не доиграть, а текущий такт начнётся заново.
        _firstBar = Math.Clamp((int)Math.Floor(TickNow / _lesson.Time.BarTicks), _firstBar, _lesson.Bars.Count - 1);
        _tick = FirstTick;
        _score = _score.Replay(FirstTick, _ => TimeSpan.MaxValue / 2).Settle(TimeSpan.MaxValue / 4);
        _stage = new Paused(problem);
        _metronome.Stop();
    }

    private void Finish(bool complete)
    {
        _tick = IsRunning ? TickNow : _tick;
        _stage = new Finished(complete);
        _metronome.Stop();
    }

    private Timeline CountInTo(int bar)
    {
        var click = _options.Click;
        var track = new ClickTrack(_lesson.Time, click.Division, click.Accent, click.CountInBars, _options.Muting, bar, _lesson.Bars.Count);
        return _metronome.Start(track, _options.Tempo, click.Volume);
    }
}
