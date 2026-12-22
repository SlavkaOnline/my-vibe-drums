using Drums.Core;

namespace Drums.App;

public enum CalibrationKey { Less, More, Toggle, Accept }

/// <param name="Output">Для какого выхода поправка. Нет, если клику негде звучать.</param>
/// <param name="Result">Нет, пока калибровка не запущена.</param>
public sealed record CalibrationState(string? Output, int LatencyMs, bool IsPlaying, CalibrationResult? Result, string? Problem);

/// <summary>Экран калибровки без отрисовки: игрок бьёт под клик, приложение предлагает поправку.</summary>
public sealed class CalibrationDesk : IDisposable
{
    public const int MinMs = -100;
    public const int MaxMs = 500;
    private const int Tempo = 80;

    private readonly IClock _clock;
    private readonly IDrumInput _input;
    private readonly IClickOutputs _outputs;
    private readonly AppSettings _settings;
    private readonly ClickTarget? _target;
    private readonly string? _key;

    private int _latencyMs;
    private Calibration? _calibration;
    private HitFilter _filter;
    private EchoTracker? _output;
    private RunningMetronome? _playing;
    private string? _problem;

    public CalibrationDesk(IClock clock, IDrumInput input, IClickOutputs outputs, IModuleSound module, AppSettings settings)
    {
        (_clock, _input, _outputs, _settings) = (clock, input, outputs, settings);
        _target = new ClickRoute(outputs, module, settings.Device).Target(settings.Metronome, settings.Click);
        _key = _target is { } target ? ClickRoute.LatencyKey(target) : null;
        _latencyMs = settings.LatencyMs(_key);
        _filter = HitFilter.Start(settings.Filter);
    }

    public CalibrationState State => new(_key, _latencyMs, _playing is not null, _calibration?.Result, _problem);

    /// <summary>Настройки с новой поправкой.</summary>
    public AppSettings Settings => _key is null ? _settings : _settings with { Latency = _settings.Latency.SetItem(_key, _latencyMs) };

    public void Press(CalibrationKey key)
    {
        _problem = null;
        switch (key)
        {
            case CalibrationKey.Less or CalibrationKey.More:
                _latencyMs = Math.Clamp(_latencyMs + (key is CalibrationKey.More ? 1 : -1), MinMs, MaxMs);
                break;
            case CalibrationKey.Toggle when _playing is null:
                Play();
                break;
            case CalibrationKey.Toggle:
                Silence();
                _calibration = null;
                break;
            case CalibrationKey.Accept when _calibration?.Result is LatencyFound found:
                _latencyMs = Math.Clamp((int)Math.Round(found.Latency.TotalMilliseconds), MinMs, MaxMs);
                _calibration = null;
                break;
        }
    }

    /// <summary>Обрабатывает удары, пришедшие с прошлого вызова.</summary>
    public void Refresh()
    {
        while (_input.Signals.TryRead(out var signal))
        {
            switch (signal)
            {
                case NoteStruck hit when _playing?.Metronome.Timeline is { } timeline && !_output!.IsEcho(hit):
                    Measure(hit, timeline);
                    break;
                case DeviceLost:
                    Interrupt("Установка отключена");
                    break;
            }
        }

        if (_playing?.Output.Problem is { } problem)
        {
            Interrupt(problem);
        }
    }

    public void Dispose() => Silence();

    private void Play()
    {
        if (_target is not { } target)
        {
            _problem = "Клику негде звучать. Выберите звук в метрономе.";
            return;
        }

        switch (_outputs.Open(target))
        {
            case ClickReady ready:
                _output = new EchoTracker(ready.Output, target);
                _calibration = Calibration.Empty;
                var track = new ClickTrack(new TimeSignature(4, 4), ClickDivision.Quarters, Accent: true);
                _playing = new RunningMetronome(_clock, _output, track, Tempo, _settings.Metronome.Volume);
                break;
            case ClickUnavailable unavailable:
                _problem = unavailable.Reason;
                break;
        }
    }

    private void Measure(NoteStruck hit, Timeline timeline)
    {
        (_filter, var verdict) = _filter.Check(hit, _settings.Kit.Recognize(hit.Note, null));
        var beat = Math.Round(timeline.TickAt(hit.At) / Lesson.TicksPerQuarter);
        if (verdict is not HitPassed || beat < 0 || _calibration is null)
        {
            return;
        }

        _calibration = _calibration.Add(hit.At - timeline.TimeOf(beat * Lesson.TicksPerQuarter));
        if (_calibration.Result is not NeedMoreHits)
        {
            Silence();
        }
    }

    private void Interrupt(string problem)
    {
        Silence();
        _calibration = null;
        _problem = problem;
    }

    private void Silence()
    {
        _playing?.Dispose();
        _playing = null;
    }
}
