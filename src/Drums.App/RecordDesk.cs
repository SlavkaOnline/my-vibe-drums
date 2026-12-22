using System.Collections.Immutable;
using System.Globalization;
using Drums.Core;

namespace Drums.App;

public enum RecordRow { Tempo, Time, Bars, CountIn }

public enum RecordKey { Up, Down, Less, More, Toggle }

/// <param name="Run">Нет, пока запись не идёт.</param>
/// <param name="Take">Готовая запись, ждёт просмотра.</param>
public sealed record RecordState(RecordPlan Plan, RecordRow Selected, RecordingSnapshot? Run, Take? Take, string? Problem);

/// <summary>Экран записи без отрисовки: настройки, запуск и подключение установки.</summary>
public sealed class RecordDesk : IDisposable
{
    private const int MaxBars = 32;
    private static readonly ImmutableList<RecordRow> Rows = [.. Enum.GetValues<RecordRow>()];

    private readonly IClock _clock;
    private readonly IDrumInputs _inputs;
    private readonly IClickOutputs _outputs;
    private readonly IModuleSound _module;
    private readonly TimeProvider _time;
    private readonly AppSettings _settings;

    private RecordPlan _plan;
    private RecordRow _selected = RecordRow.Tempo;
    private string? _problem;
    private Take? _take;
    private Recording? _recording;
    private IDrumInput? _input;
    private IClickOutput? _output;
    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;

    public RecordDesk(IClock clock, IDrumInputs inputs, IClickOutputs outputs, IModuleSound module, TimeProvider time, AppSettings settings)
    {
        (_clock, _inputs, _outputs, _module, _time, _settings) = (clock, inputs, outputs, module, time, settings);
        var click = settings.Metronome;
        _plan = new RecordPlan(click.Tempo, click.Time, Bars: 2, click.CountInBars);
    }

    public RecordState State
    {
        get
        {
            var run = _recording?.Snapshot;
            switch (run?.Stage)
            {
                case Recorded:
                    Close();
                    if (run.Notes.IsEmpty)
                    {
                        _problem = "Ударов не слышно, записывать нечего. Попробуйте ещё раз.";
                    }
                    else
                    {
                        var title = _time.GetLocalNow().ToString("'Запись' dd.MM HH:mm", CultureInfo.InvariantCulture);
                        _take = new Take(title, _plan.Tempo, _plan.Time, [new CapturedPart("", run.Notes)], _settings.Kit, _plan.Bars, []);
                    }

                    run = null;
                    break;
                case RecordingLost lost:
                    Close();
                    (_problem, run) = (lost.Reason, null);
                    break;
            }

            return new RecordState(_plan, _selected, run, _take, _problem);
        }
    }

    public void Press(RecordKey key)
    {
        _problem = null;
        if (_recording is not null)
        {
            if (key is RecordKey.Toggle)
            {
                Close();
            }

            return;
        }

        switch (key)
        {
            case RecordKey.Up or RecordKey.Down:
                _selected = Rows[Math.Clamp(Rows.IndexOf(_selected) + (key is RecordKey.Down ? 1 : -1), 0, Rows.Count - 1)];
                break;
            case RecordKey.Less or RecordKey.More:
                Change(key is RecordKey.More ? 1 : -1);
                break;
            case RecordKey.Toggle:
                Start();
                break;
        }
    }

    /// <summary>Забывает запись, можно играть заново.</summary>
    public void Discard() => _take = null;

    public void Dispose() => Close();

    private void Change(int by)
    {
        var times = MetronomeDesk.Times;
        _plan = _selected switch
        {
            RecordRow.Tempo => _plan with { Tempo = Math.Clamp(_plan.Tempo + by, Lesson.MinTempo, Lesson.MaxTempo) },
            RecordRow.Time => _plan with { Time = times[Math.Clamp(Math.Max(0, times.IndexOf(_plan.Time)) + by, 0, times.Count - 1)] },
            RecordRow.Bars => _plan with { Bars = Math.Clamp(_plan.Bars + by, 1, MaxBars) },
            _ => _plan with { CountInBars = Math.Clamp(_plan.CountInBars + by, 1, 4) },
        };
    }

    private void Start()
    {
        _take = null;
        if (_settings.Kit.IsEmpty)
        {
            _problem = "Сначала пройдите настройку установки: приложение не знает, где какой барабан.";
            return;
        }

        if (new ClickRoute(_outputs, _module, _settings.Device).Target(_settings.Metronome, _settings.Click) is not { } target)
        {
            _problem = "Клику негде звучать. Выберите звук в метрономе.";
            return;
        }

        switch (KitLink.Open(_inputs, _settings.Device))
        {
            case Connected connected:
                _input = connected.Input;
                break;
            case KitMissing missing:
                _problem = missing.Reason;
                return;
        }

        switch (_outputs.Open(target))
        {
            case ClickReady ready:
                _output = ready.Output;
                break;
            case ClickUnavailable unavailable:
                _problem = unavailable.Reason;
                Close();
                return;
        }

        var latency = TimeSpan.FromMilliseconds(_settings.LatencyMs(ClickRoute.LatencyKey(target)));
        var recording = new Recording(_clock, _input!, new EchoTracker(_output!, target), _plan, _settings.Metronome, latency, _settings.Kit, _settings.Filter);
        _recording = recording;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _running = Task.Run(() => recording.RunAsync(stop));
    }

    private void Close()
    {
        _stop?.Cancel();
        _running.Wait();
        _input?.Dispose();
        _output?.Dispose();
        _stop?.Dispose();
        (_recording, _input, _output, _stop) = (null, null, null, null);
    }
}
