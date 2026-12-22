using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Что и как записывать.</summary>
public sealed record RecordPlan(int Tempo, TimeSignature Time, int Bars, int CountInBars);

public sealed record RecordingBars;

public sealed record Recorded;

public sealed record RecordingLost(string Reason);

public union RecordingStage(CountingIn, RecordingBars, Recorded, RecordingLost);

/// <param name="Tick">Место от начала первого такта, на отсчёте отрицательное.</param>
public sealed record RecordingSnapshot(RecordPlan Plan, RecordingStage Stage, double Tick, ImmutableList<CapturedNote> Notes);

/// <summary>Записывает заданное число тактов под метроном. Удары хранятся как сыграны, без выравнивания.</summary>
public sealed class Recording
{
    // Первую долю часто играют чуть раньше клика.
    private const double EarliestTick = -Lesson.TicksPerQuarter / 2.0;
    private static readonly TimeSpan Delivery = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(5);

    private readonly Lock _gate = new();
    private readonly IClock _clock;
    private readonly IDrumInput _input;
    private readonly EchoTracker _output;
    private readonly RecordPlan _plan;
    private readonly TimeSpan _latency;
    private readonly DrumKit _kit;
    private readonly Metronome _metronome;
    private readonly Timeline _timeline;

    private HitFilter _filter;
    private RecordingStage _stage = new CountingIn();
    private ImmutableList<CapturedNote> _notes = [];

    /// <summary>Сразу начинает отсчёт. Вход и выход закрывает тот, кто их открыл.</summary>
    public Recording(IClock clock, IDrumInput input, EchoTracker output, RecordPlan plan, MetronomeSettings click, TimeSpan latency, DrumKit kit, FilterSettings filter)
    {
        (_clock, _input, _output, _plan, _latency, _kit) = (clock, input, output, plan, latency, kit);
        _filter = HitFilter.Start(filter);
        _metronome = new Metronome(clock, output);
        _timeline = _metronome.Start(new ClickTrack(plan.Time, click.Division, click.Accent, plan.CountInBars, EndBar: plan.Bars), plan.Tempo, click.Volume);
    }

    public RecordingSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return new RecordingSnapshot(_plan, _stage, Math.Min(EndTick, _timeline.TickAt(_clock.Now - _latency)), _notes);
            }
        }
    }

    private int EndTick => _plan.Bars * _plan.Time.BarTicks;

    private bool IsRunning => _stage is CountingIn or RecordingBars;

    /// <summary>Принимает удары, пришедшие с прошлого вызова.</summary>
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
                switch (signal)
                {
                    case NoteStruck hit when !_output.IsEcho(hit):
                        Keep(hit);
                        break;
                    case DeviceLost:
                        End(new RecordingLost("Установка отключена, запись прервана."));
                        break;
                }
            }

            var heard = _clock.Now - _latency;
            if (!IsRunning)
            {
                return;
            }

            if (_output.Problem is { } problem)
            {
                End(new RecordingLost(problem));
            }
            else if (heard - Delivery > _timeline.TimeOf(EndTick))
            {
                End(new Recorded());
            }
            else if (heard >= _timeline.TimeOf(0))
            {
                _stage = new RecordingBars();
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested && Snapshot.Stage is (CountingIn or RecordingBars))
        {
            Pump();
            await Task.Delay(Period, cancellation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _metronome.Stop();
    }

    private void Keep(NoteStruck hit)
    {
        (_filter, var verdict) = _filter.Check(hit, _kit.Recognize(hit.Note));
        var tick = _timeline.TickAt(hit.At - _latency);
        if (verdict is HitPassed && tick >= EarliestTick && tick < EndTick)
        {
            _notes = _notes.Add(new CapturedNote(tick, hit.Note, hit.Velocity));
        }
    }

    private void End(RecordingStage stage)
    {
        _stage = stage;
        _metronome.Stop();
    }
}
