using System.Collections.Immutable;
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
    Muting? Muting = null)
{
    public PracticeMode Mode { get; init; } = new WholeLesson();
}

public sealed record CountingIn;

public sealed record PlayingLesson;

/// <param name="Problem">Почему тренировка встала сама, или null, если паузу поставил игрок.</param>
public sealed record Paused(string? Problem);

/// <param name="Complete">Урок сыгран до конца.</param>
public sealed record Finished(bool Complete);

public union PracticeStage(CountingIn, PlayingLesson, Paused, Finished);

/// <param name="Tempo">Темп в этом месте.</param>
/// <param name="Tick">Музыкальное место от начала урока. На отсчёте меньше <paramref name="StartTick"/>.</param>
/// <param name="StartTick">Начало такта, с которого идёт или пойдёт игра.</param>
/// <param name="Score">Все ноты урока с результатами нынешнего прохода.</param>
public sealed record PracticeSnapshot(Lesson Lesson, int Tempo, PracticeStage Stage, double Tick, int StartTick, Score Score)
{
    /// <summary>Темп, который начнётся дальше. Нет, если смена не ожидается.</summary>
    public int? NextTempo { get; init; }

    /// <summary>Номер прохода с нуля.</summary>
    public int Pass { get; init; }

    /// <summary>Оценённые проходы по порядку. Обычное прохождение - один проход.</summary>
    public ImmutableList<PassResult> Passes { get; init; } = [];

    /// <summary>Что сыграть, чтобы ползунок пошёл дальше. Только при ожидании ноты.</summary>
    public ImmutableList<Pad> Awaited { get; init; } = [];

    /// <summary>В этом такте клик молчит.</summary>
    public bool IsMuted { get; init; }
}

/// <summary>Прохождение урока в одном из режимов.</summary>
public interface IPracticeSession
{
    PracticeSnapshot Snapshot { get; }

    void Pause();

    /// <param name="input">Новое соединение, если прежнее оборвалось.</param>
    void Resume(IDrumInput? input = null);

    void Stop();

    /// <summary>Идёт, пока урок не закончен или не отменён.</summary>
    Task RunAsync(CancellationToken cancellation);
}

/// <summary>Ведёт прохождение урока под метроном. Интерфейс даёт команды и берёт <see cref="Snapshot"/>, когда ему удобно.</summary>
public sealed class PracticeSession : IPracticeSession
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

    // Места внутри считаются подряд через все проходы, а наружу отдаются местами урока.
    private readonly LoopedBars _loop;
    private readonly int _passBars;
    private readonly ImmutableList<ScoredNote> _lessonNotes;
    private readonly ImmutableList<ScoredNote> _passNotes;

    private IDrumInput _input;
    private Timeline _timeline;

    // Нынешний и следующий проходы вместе: ранний удар на стыке должен найти ноту нового прохода.
    private Score _score;
    private ImmutableList<PassResult> _passes = [];
    private HitFilter _filter;
    private PracticeStage _stage = new CountingIn();
    private int _firstBar;
    private int _passAfterCountIn;
    private double _tick;
    private int _tempo;
    private int _tempoBefore;
    private double _tempoFrom;
    private TempoRamp? _ramp;

    /// <summary>Сразу начинает отсчёт. Вход и выход закрывает тот, кто их открыл.</summary>
    public PracticeSession(IClock clock, IDrumInput input, EchoTracker output, Lesson lesson, PracticeOptions options)
    {
        (_clock, _input, _output, _lesson, _options) = (clock, input, output, lesson, options);
        _loop = options.Mode switch
        {
            LoopedBars loop => loop,
            WholeLesson => new LoopedBars(0, lesson.Bars.Count, Passes: 1, Ramp: null),
            WaitForNotes => throw new ArgumentException("Waiting mode is run by WaitingSession", nameof(options)),
        };
        _ramp = _loop.Ramp;
        _passBars = _loop.EndBar - _loop.FirstBar;
        _firstBar = _loop.FirstBar;
        (_tempo, _tempoBefore, _tempoFrom) = (options.Tempo, options.Tempo, FirstTick);
        _lessonNotes = Score.Start(lesson, options.Windows, _ => TimeSpan.Zero).Notes;
        _passNotes = _lessonNotes.FindAll(note => note.Tick >= FirstTick && note.Tick < FirstTick + PassTicks);

        _metronome = new Metronome(clock, output);
        _filter = HitFilter.Start(options.Filter);
        _timeline = CountInTo(_firstBar);
        _score = new Score(options.Windows, [], []);
        AddNotesOf(0);
        AddNotesOf(1);
    }

    public PracticeSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                var tick = IsRunning ? TickNow : _tick;
                var pass = PassAt(Math.Max(tick, FirstTick));
                var offset = pass * PassTicks;
                var tempo = _stage is Paused ? TempoAfterPause : (int)Math.Round(_timeline.TempoAt(Math.Max(tick, FirstTick)));
                return new PracticeSnapshot(_lesson, tempo, _stage, tick - offset, FirstTick - offset, OnLesson(ScoreOf(pass)))
                {
                    NextTempo = _stage is not Finished && tempo != _tempo ? _tempo : null,
                    Pass = pass,
                    Passes = _passes,
                    IsMuted = _stage is PlayingLesson && Muting?.Mutes((int)(tick / BarTicks)) is true,
                };
            }
        }
    }

    private bool IsRunning => _stage is CountingIn or PlayingLesson;

    private Muting? Muting => _options.Muting is { } muting ? muting with { FirstBar = _loop.FirstBar } : null;

    private int BarTicks => _lesson.Time.BarTicks;

    private int TempoAfterPause => FirstTick >= _tempoFrom ? _tempo : _tempoBefore;

    private int PassTicks => _passBars * BarTicks;

    private int FirstTick => _firstBar * BarTicks;

    /// <summary>Такт, на котором всё кончится. Нет, если повтор идёт до остановки.</summary>
    private int? EndBar => _loop.Passes == 0 ? null : _loop.FirstBar + (_loop.Passes * _passBars);

    /// <summary>Время, которое игрок слышит: клик доходит до него с задержкой.</summary>
    private TimeSpan HeardNow => _clock.Now - _options.Latency;

    private double TickNow => Math.Min(EndBar * BarTicks ?? double.MaxValue, _timeline.TickAt(HeardNow));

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
            while (_input.Signals.TryRead(out _))
            {
            }

            if (_stage is Paused { Problem: not null } && _input.Signals.Completion.IsCompleted)
            {
                return;
            }

            CountIn();
            if (FirstTick == StartOf(_passes.Count))
            {
                _passAfterCountIn = _passes.Count;
            }
        }
    }

    /// <summary>Во время игры темп меняется со следующего такта, на отсчёте и паузе сразу.</summary>
    public void ChangeTempo(int tempo)
    {
        lock (_gate)
        {
            Pump();
            _ramp = _ramp is { } ramp ? ramp with { Min = Math.Min(ramp.Min, tempo), Max = Math.Max(ramp.Max, tempo) } : null;
            switch (_stage)
            {
                case PlayingLesson:
                    _tempoBefore = (int)Math.Round(_timeline.TempoAt(TickNow));
                    _tempo = tempo;
                    ChangeTempoFrom((Math.Floor(TickNow / BarTicks) + 1) * BarTicks, BarTicks);
                    break;
                case Paused:
                    (_tempo, _tempoBefore, _tempoFrom) = (tempo, tempo, FirstTick);
                    break;
                case CountingIn:
                    (_tempo, _tempoBefore, _tempoFrom) = (tempo, tempo, FirstTick);
                    CountIn();
                    break;
            }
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

            var heard = HeardNow - Delivery;
            _score = _score.Settle(heard);
            while (!IsLast(_passes.Count) && heard > ClosingOf(_passes.Count))
            {
                ClosePass(isComplete: true);
            }

            if (IsLast(_passes.Count) && heard > (_score.Notes.IsEmpty ? _timeline.TimeOf(StartOf(_passes.Count + 1)) : LastWindowOf(_passes.Count)))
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

    private void Judge(NoteStruck struck)
    {
        var pad = _options.Kit.Recognize(struck.Note);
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

        // Ноты прошлых тактов уже не доиграть, а текущий такт начнётся заново. Оценённый проход не возвращается.
        var bar = Math.Max((int)Math.Floor(TickNow / BarTicks), _loop.FirstBar + (_passes.Count * _passBars));
        _firstBar = Math.Min(Math.Max(bar, _firstBar), EndBar - 1 ?? int.MaxValue);
        _tick = FirstTick;
        _stage = new Paused(problem);
        _metronome.Stop();
        _score = _score.Replay(FirstTick, _ => TimeSpan.MaxValue / 2).Settle(TimeSpan.MaxValue / 4);
        while (StartOf(_passes.Count + 1) <= FirstTick)
        {
            ClosePass(isComplete: true);
        }
    }

    private void Finish(bool complete)
    {
        _tick = IsRunning ? TickNow : _tick;
        _stage = new Finished(complete);
        _metronome.Stop();
        var last = ScoreOf(_passes.Count);
        if (complete || !last.Extras.IsEmpty || last.Notes.Exists(note => note.Result is not Pending))
        {
            ClosePass(complete);
        }
    }

    private int StartOf(int pass) => (_loop.FirstBar + (pass * _passBars)) * BarTicks;

    private int PassAt(double tick) =>
        Math.Clamp((int)Math.Floor((tick - StartOf(0)) / PassTicks), 0, _loop.Passes == 0 ? int.MaxValue : _loop.Passes - 1);

    private bool IsLast(int pass) => pass == _loop.Passes - 1;

    private TimeSpan LastWindowOf(int pass) =>
        _passNotes.IsEmpty ? TimeSpan.MinValue : _timeline.TimeOf(_passNotes[^1].Tick + (pass * PassTicks)) + _options.Windows.Good;

    /// <summary>Когда проход можно оценить: последняя нота закрыта, а новые удары относятся уже к началу следующего.</summary>
    private TimeSpan ClosingOf(int pass)
    {
        var beforeNext = _timeline.TimeOf(StartOf(pass + 1)) - _options.Windows.Good;
        var lastWindow = LastWindowOf(pass);
        return lastWindow > beforeNext ? lastWindow : beforeNext;
    }

    private void AddNotesOf(int pass)
    {
        if (_loop.Passes != 0 && pass >= _loop.Passes)
        {
            return;
        }

        var added = _passNotes.Select(note => note.Tick + (pass * PassTicks)).Zip(_passNotes, (tick, note) => note with { Tick = tick, At = _timeline.TimeOf(tick) });
        _score = _score with { Notes = _score.Notes.AddRange(added) };
    }

    /// <summary>Убирает первый неоценённый проход из игры в результаты и решает, не пора ли сменить темп.</summary>
    private void ClosePass(bool isComplete)
    {
        var pass = _passes.Count;
        var tempo = (int)Math.Round(_timeline.TempoAt(StartOf(pass)));
        var closed = new PassResult(pass, tempo, isComplete, pass != _passAfterCountIn, ScoreOf(pass));
        _score = _score with
        {
            Notes = _score.Notes.RemoveRange(0, Math.Min(_passNotes.Count, _score.Notes.Count)),
            Extras = _score.Extras.RemoveAll(extra => OwnerOf(extra) == pass),
        };
        _passes = _passes.Add(closed);
        AddNotesOf(pass + 2);

        if (_stage is Finished || _ramp is not { } ramp || ramp.Growth.Next(_passes, _tempo, ramp.Min, ramp.Max) is var next && next == _tempo)
        {
            return;
        }

        (_tempoBefore, _tempo) = (_tempo, next);
        ChangeTempoFrom(StartOf(pass + 1), PassTicks);
    }

    /// <param name="every">На сколько отложить смену, если клики в прежнем темпе уже отданы.</param>
    private void ChangeTempoFrom(double from, double every)
    {
        _tempoFrom = from;
        if (_metronome.ChangeTempoFrom(from, every, _tempo) is { } changed)
        {
            (_tempoFrom, _timeline) = changed;
            _score = _score.Retime(tick => _timeline.TimeOf(tick));
        }
    }

    /// <summary>Ноты и лишние удары одного прохода на местах урока.</summary>
    private Score ScoreOf(int pass)
    {
        if (pass < _passes.Count)
        {
            return _passes[pass].Score;
        }

        var offset = pass * PassTicks;
        return _score with
        {
            Notes = [.. _score.Notes.Skip((pass - _passes.Count) * _passNotes.Count).Take(_passNotes.Count).Select(note => note with { Tick = note.Tick - offset })],
            Extras = [.. _score.Extras.Where(extra => OwnerOf(extra) == pass).Select(extra => extra with { Tick = Math.Max(StartOf(0), extra.Tick - offset) })],
        };
    }

    /// <summary>Лишний удар перед самым началом прохода относится уже к нему.</summary>
    private int OwnerOf(PlayedHit extra)
    {
        var pass = _passes.Count;
        var next = StartOf(pass + 1);
        return !IsLast(pass) && (extra.Tick >= next || extra.At > _timeline.TimeOf(next) - _options.Windows.Good) ? pass + 1 : pass;
    }

    private Score OnLesson(Score pass)
    {
        var first = _lessonNotes.FindIndex(note => note.Tick >= StartOf(0));
        return pass.Notes.IsEmpty
            ? pass with { Notes = _lessonNotes }
            : pass with { Notes = _lessonNotes.RemoveRange(first, _passNotes.Count).InsertRange(first, pass.Notes) };
    }

    /// <summary>Отсчёт перед нынешним тактом, ноты с него играются заново.</summary>
    private void CountIn()
    {
        _stage = new CountingIn();
        _timeline = CountInTo(_firstBar);
        if (_tempoFrom > FirstTick)
        {
            ChangeTempoFrom(_tempoFrom, BarTicks);
        }

        _score = _score.Replay(FirstTick, tick => _timeline.TimeOf(tick));
    }

    private Timeline CountInTo(int bar)
    {
        var click = _options.Click;
        var track = new ClickTrack(_lesson.Time, click.Division, click.Accent, click.CountInBars, Muting, bar, EndBar);
        return _metronome.Start(track, TempoAfterPause, click.Volume);
    }
}
