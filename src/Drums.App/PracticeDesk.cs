using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public enum PracticeKey { Toggle, Left, Right, Up, Down, Faster, Slower, Back, Forward, Widen, Narrow, Setup, Legend, Stop }

/// <summary>Итог законченной тренировки.</summary>
/// <param name="Previous">Прошлый раз с теми же нотами.</param>
/// <param name="HistoryProblem">Почему тренировка не сохранена.</param>
public sealed record PracticeOutcome(PracticeReport Report, PastPractice? Previous, string? HistoryProblem);

/// <param name="Run">Нет, пока урок ни разу не запускали.</param>
/// <param name="NotSetUp">Барабаны из урока, которых нет в настройке установки.</param>
public sealed record PracticeState(
    Lesson Lesson,
    PracticePlan Plan,
    bool ShowLegend,
    ImmutableList<Drum> NotSetUp,
    PracticeSnapshot? Run,
    string? Problem)
{
    /// <summary>Выбранная строка настроек. Нет, если список закрыт.</summary>
    public PlanField? Selected { get; init; }

    /// <summary>Нет, пока урок не закончен или в нём ничего не сыграно.</summary>
    public PracticeOutcome? Outcome { get; init; }

    /// <summary>Итог открыт поверх нот.</summary>
    public bool ShowsOutcome { get; init; }

    /// <summary>Урок идёт или стоит на паузе.</summary>
    public bool IsActive => Run is { Stage: not Finished };
}

/// <summary>Экран урока без отрисовки: настройки прохождения, запуск, пауза и подключение установки.</summary>
public sealed class PracticeDesk : IDisposable
{
    private readonly IClock _clock;
    private readonly IDrumInputs _inputs;
    private readonly IClickOutputs _outputs;
    private readonly IModuleSound _module;
    private readonly IPracticeHistory _history;
    private readonly TimeProvider _time;
    private readonly AppSettings _settings;
    private readonly Lesson _lesson;
    private readonly DrumKit _kit;
    private readonly ImmutableList<Drum> _notSetUp;

    private PracticePlan _plan;
    private PlanField? _selected;
    private bool _showLegend;
    private volatile PracticeOutcome? _outcome;
    private bool _outcomeClosed;
    private string? _problem;
    private IPracticeSession? _session;
    private IDrumInput? _input;
    private IClickOutput? _output;
    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;

    public PracticeDesk(IClock clock, IDrumInputs inputs, IClickOutputs outputs, IModuleSound module, IPracticeHistory history, TimeProvider time, AppSettings settings, Lesson lesson)
    {
        (_clock, _inputs, _outputs, _module, _settings, _lesson) = (clock, inputs, outputs, module, settings, lesson);
        (_history, _time, _kit) = (history, time, settings.Kit.For(lesson));
        (_plan, _showLegend) = (PracticePlan.For(lesson, settings), settings.ShowLegend);
        var known = _kit.Pads.Values.Select(pad => pad.Drum).ToHashSet();
        var needed = lesson.Bars.SelectMany(bar => bar.Notes).Select(note => note.Pad.Drum).ToHashSet();
        _notSetUp = Staff.Drums.RemoveAll(drum => !needed.Contains(drum) || known.Contains(drum));
    }

    public PracticeState State
    {
        get
        {
            var outcome = _outcome;
            return new PracticeState(_lesson, _plan, _showLegend, _notSetUp, _session?.Snapshot, _problem)
            {
                Selected = _selected,
                Outcome = outcome,
                ShowsOutcome = outcome is not null && !_outcomeClosed,
            };
        }
    }

    /// <summary>Настройки с тем, что игрок поменял на этом экране.</summary>
    public AppSettings Settings => _settings with
    {
        Level = _plan.Level,
        Growth = _plan.Growth,
        ShowLegend = _showLegend,
        Metronome = _settings.Metronome with { CountInBars = _plan.CountInBars },
    };

    public void Press(PracticeKey key)
    {
        _problem = null;
        var state = State;
        var isActive = state.IsActive;
        switch (key)
        {
            case PracticeKey.Legend:
                _showLegend = !_showLegend;
                break;
            case PracticeKey.Setup or PracticeKey.Stop when _selected is not null:
                _selected = null;
                break;
            case PracticeKey.Stop when state.ShowsOutcome:
                _outcomeClosed = true;
                break;
            case PracticeKey.Setup when state is { ShowsOutcome: true, Outcome.Report.WorstBar: { } worst }:
                _plan = _plan with { IsLoop = true, FromBar = worst + 1, ToBar = worst + 1 };
                Start();
                break;
            case PracticeKey.Setup when !isActive:
                _outcomeClosed = true;
                _selected = _plan.Fields[0];
                break;
            case PracticeKey.Stop when !isActive:
                _plan = _plan with { IsLoop = false };
                break;
            case PracticeKey.Stop:
                _session?.Stop();
                break;
            case PracticeKey.Toggle when isActive:
                PauseOrResume();
                break;
            case PracticeKey.Toggle:
                _selected = null;
                Start();
                break;
            case PracticeKey.Up or PracticeKey.Down when _selected is { } selected:
                var fields = _plan.Fields;
                _selected = fields[Math.Clamp(fields.IndexOf(selected) + (key is PracticeKey.Down ? 1 : -1), 0, fields.Count - 1)];
                break;
            case PracticeKey.Left or PracticeKey.Right when _selected is { } field:
                _plan = _plan.Change(field, key is PracticeKey.Right ? 1 : -1);
                break;
            case PracticeKey.Faster or PracticeKey.Slower:
                ChangeTempo(key is PracticeKey.Faster ? 1 : -1);
                break;
            case PracticeKey.Left or PracticeKey.Right:
                ChangeTempo(key is PracticeKey.Right ? 1 : -1);
                break;
            case PracticeKey.Back or PracticeKey.Forward when !isActive && _selected is null:
                _outcomeClosed = true;
                _plan = _plan.MoveBars(key is PracticeKey.Forward ? 1 : -1);
                break;
            case PracticeKey.Widen or PracticeKey.Narrow when !isActive && _selected is null:
                _outcomeClosed = true;
                _plan = _plan.ResizeBars(key is PracticeKey.Widen ? 1 : -1);
                break;
            case PracticeKey.Up or PracticeKey.Down when !isActive:
                _plan = _plan.Change(PlanField.Level, key is PracticeKey.Up ? 1 : -1);
                break;
        }
    }

    /// <summary>Меняет длину отсчёта для следующего прохождения.</summary>
    public void CountIn(int bars)
    {
        if (!State.IsActive)
        {
            _plan = _plan with { CountInBars = Math.Clamp(bars, 1, 4) };
        }
    }

    /// <summary>Ставит темп числом. Во время игры он начинается так же, как от клавиш: со следующего такта.</summary>
    public void SetTempo(int tempo)
    {
        _problem = null;
        var current = State is { IsActive: true, Run: { } run } ? run.NextTempo ?? run.Tempo : _plan.Tempo;
        if (Math.Clamp(tempo, Lesson.MinTempo, Lesson.MaxTempo) - current is not 0 and var by)
        {
            ChangeTempo(by);
        }
    }

    /// <summary>Весь урок по кругу до остановки или один раз. Во время игры и на итоге не меняется.</summary>
    public void LoopWhole(bool isOn)
    {
        if (State is { IsActive: false, ShowsOutcome: false })
        {
            _problem = null;
            _plan = isOn ? _plan with { IsLoop = true, FromBar = 1, ToBar = _plan.Bars, Passes = 0 } : _plan with { IsLoop = false };
        }
    }

    public void Dispose() => Close();

    private void ChangeTempo(int by)
    {
        if (_plan.Waits)
        {
            return;
        }

        // Авторост мог уже увести темп от заданного.
        if (_session is PracticeSession { Snapshot: { Stage: not Finished } run } session)
        {
            _plan = (_plan with { Tempo = run.NextTempo ?? run.Tempo }).Change(PlanField.Tempo, by);
            session.ChangeTempo(_plan.Tempo);
            return;
        }

        _plan = _plan.Change(PlanField.Tempo, by);
    }

    private void Start()
    {
        Close();
        (_outcome, _outcomeClosed) = (null, false);
        if (_kit.IsEmpty)
        {
            _problem = "Сначала пройдите настройку установки: приложение не знает, где какой барабан.";
            return;
        }

        if (_plan.Mode is WaitForNotes wait)
        {
            if (Connect() is { } kit)
            {
                _input = kit;
                Run(new WaitingSession(kit, _lesson, wait, _plan.Tempo, _kit, _settings.Filter));
            }

            return;
        }

        if (new ClickRoute(_outputs, _module, _settings.Device).Target(_settings.Metronome, _settings.Click) is not { } target)
        {
            _problem = "Клику негде звучать. Выберите звук в метрономе.";
            return;
        }

        if (Connect() is not { } input)
        {
            return;
        }

        _input = input;
        switch (_outputs.Open(target))
        {
            case ClickReady ready:
                _output = ready.Output;
                var latency = TimeSpan.FromMilliseconds(_settings.LatencyMs(ClickRoute.LatencyKey(target)));
                Run(new PracticeSession(_clock, input, new EchoTracker(ready.Output, target), _lesson, new PracticeOptions(
                    _plan.Tempo, HitWindows.Of(_plan.Level), Settings.Metronome, latency, _kit, _settings.Filter, _plan.Muting)
                {
                    Mode = _plan.Mode,
                }));
                break;
            case ClickUnavailable unavailable:
                _problem = unavailable.Reason;
                break;
        }
    }

    private void Run(IPracticeSession session)
    {
        _session = session;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        var (mode, windows) = (_plan.Mode, HitWindows.Of(_plan.Level));
        _running = Task.Run(async () =>
        {
            await session.RunAsync(stop);
            session.Stop();
            _outcome = Conclude(session.Snapshot, mode, windows);
        });
    }

    /// <summary>Подводит итог и сохраняет его. К этому времени игра закончена, и диск ей не мешает.</summary>
    private PracticeOutcome? Conclude(PracticeSnapshot end, PracticeMode mode, HitWindows windows)
    {
        var report = PracticeReport.Of(_lesson.Time, end.Passes);
        if (report.Summary.SuccessPercent is null)
        {
            return null;
        }

        var hash = _lesson.ContentHash();
        var previous = mode is not WaitForNotes && _history.Load(_lesson.Id) is HistoryLoaded loaded ? loaded.Practices.Find(past => past.ContentHash == hash && past.Kind is not PracticeKind.Wait) : null;
        var saving = _history.Save(new PracticeRecord(_time.GetUtcNow(), _lesson, mode, windows, end.Stage is Finished { Complete: true }, end.Passes));
        return new PracticeOutcome(report, previous, saving is HistoryUnavailable unavailable ? unavailable.Reason : null);
    }

    private void PauseOrResume()
    {
        if (_session!.Snapshot.Stage is not Paused paused)
        {
            _session.Pause();
            return;
        }

        if (_output?.Problem is not null)
        {
            _problem = "Звук клика пропал. Остановите урок и начните заново.";
            return;
        }

        if (paused.Problem is null || !_input!.Signals.Completion.IsCompleted)
        {
            _session.Resume();
        }
        else if (Connect() is { } input)
        {
            _input.Dispose();
            _input = input;
            _session.Resume(input);
        }
    }

    private IDrumInput? Connect()
    {
        switch (KitLink.Open(_inputs, _settings.Device))
        {
            case Connected connected:
                return connected.Input;
            case KitMissing missing:
                _problem = missing.Reason;
                return null;
            default:
                return null;
        }
    }

    private void Close()
    {
        _stop?.Cancel();
        _running.Wait();
        _session?.Stop();
        _session = null;
        _input?.Dispose();
        _input = null;
        _output?.Dispose();
        _output = null;
        _stop?.Dispose();
        _stop = null;
    }
}
