using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public enum MetronomeRow { Tempo, Time, Division, Accent, Volume, CountIn, Sound }

public enum MetronomeKey { Up, Down, Less, More, Toggle, Confirm, Refuse }

public sealed record Adjusting;

/// <summary>Модуль сыграл пробную ноту, ждём ответа, слышна ли она.</summary>
public sealed record TryingModule(ModuleNote Note);

public union MetronomeStage(Adjusting, TryingModule);

/// <param name="Sound">Чем звучит клик, словами.</param>
/// <param name="Position">Нет, когда метроном стоит.</param>
public sealed record MetronomeState(
    MetronomeSettings Settings,
    ModuleNote? Click,
    MetronomeRow Selected,
    MetronomeStage Stage,
    string Sound,
    MetronomePosition? Position,
    string? Problem);

/// <summary>Экран метронома без отрисовки: настройки, пробный клик и сам клик.</summary>
public sealed class MetronomeDesk : IDisposable
{
    public static ImmutableList<TimeSignature> Times { get; } =
        [new(2, 4), new(3, 4), new(4, 4), new(5, 4), new(6, 8), new(7, 8), new(9, 8), new(12, 8)];

    private static readonly ImmutableList<ClickDivision> Divisions = [.. Enum.GetValues<ClickDivision>()];
    private static readonly ImmutableList<MetronomeRow> Rows = [.. Enum.GetValues<MetronomeRow>()];

    private readonly IClock _clock;
    private readonly IClickOutputs _outputs;
    private readonly IModuleSound _module;
    private readonly ImmutableList<AudioOutput> _audio;
    private readonly MidiPort? _port;
    private readonly string? _kitAudio;

    private MetronomeSettings _settings;
    private ModuleNote? _click;
    private MetronomeRow _selected = MetronomeRow.Tempo;
    private MetronomeStage _stage = new Adjusting();
    private string? _problem;
    private bool _resume;
    private Session? _session;

    private sealed record Session(IClickOutput Output, Metronome Metronome, CancellationTokenSource Stop, Task Running);

    public MetronomeDesk(IClock clock, IClickOutputs outputs, IModuleSound module, AppSettings settings)
    {
        (_clock, _outputs, _module) = (clock, outputs, module);
        (_settings, _click) = (settings.Metronome, settings.Click);
        _audio = [.. outputs.AudioOutputs()];

        var ports = module.List();
        _port = settings.Device is { } device
            ? KitNames.Closest(ports, port => port.Name, device)
            : ports.FirstOrDefault(port => KitNames.Closest(_audio, output => output.Name, port.Name) is not null)
                ?? (ports.Count == 1 ? ports[0] : null);
        _kitAudio = (settings.Device ?? _port?.Name) is { } kit ? KitNames.Closest(_audio, output => output.Name, kit)?.Name : null;
    }

    public MetronomeState State
    {
        get
        {
            if (_session?.Output.Problem is { } lost)
            {
                Silence();
                _problem = lost;
            }

            return new(_settings, _click, _selected, _stage, Sound, _session?.Metronome.Position, _problem);
        }
    }

    private string? AudioName =>
        _settings.AudioOutput ?? _kitAudio ?? (_audio.Find(output => output.IsDefault) ?? _audio.FirstOrDefault())?.Name;

    private string Sound => _settings.Source is ClickSource.Module
        ? $"MIDI-нота {_click?.Note}, играет модуль"
        : AudioName ?? "нет звуковых выходов";

    public void Press(MetronomeKey key)
    {
        _problem = null;
        if (_stage is TryingModule trying)
        {
            Answer(trying, key);
        }
        else
        {
            Adjust(key);
        }
    }

    public void Dispose() => Silence();

    private void Adjust(MetronomeKey key)
    {
        switch (key)
        {
            case MetronomeKey.Up:
                _selected = Step(Rows, _selected, -1);
                break;
            case MetronomeKey.Down:
                _selected = Step(Rows, _selected, 1);
                break;
            case MetronomeKey.Less:
                ChangeSelected(-1);
                break;
            case MetronomeKey.More:
                ChangeSelected(1);
                break;
            case MetronomeKey.Toggle or MetronomeKey.Confirm:
                if (_session is null)
                {
                    Play();
                }
                else
                {
                    Silence();
                }

                break;
        }
    }

    private void ChangeSelected(int by)
    {
        if (_selected is MetronomeRow.Sound)
        {
            ChangeSound(by);
            return;
        }

        var before = _settings;
        _settings = _selected switch
        {
            MetronomeRow.Tempo => before with { Tempo = Math.Clamp(before.Tempo + by, Lesson.MinTempo, Lesson.MaxTempo) },
            MetronomeRow.Time => before with { Time = Step(Times, before.Time, by) },
            MetronomeRow.Division => before with { Division = Step(Divisions, before.Division, by) },
            MetronomeRow.Accent => before with { Accent = !before.Accent },
            MetronomeRow.Volume => before with { Volume = Math.Clamp(before.Volume + (5 * by), 0, 100) },
            MetronomeRow.CountIn => before with { CountInBars = Math.Clamp(before.CountInBars + by, 1, 4) },
            _ => before,
        };

        if (_session is not { } session)
        {
            return;
        }

        if (before.Time == _settings.Time)
        {
            session.Metronome.Change(Track, _settings.Tempo, _settings.Volume);
        }
        else
        {
            session.Metronome.Start(Track, _settings.Tempo, _settings.Volume);
        }
    }

    private ClickTrack Track => new(_settings.Time, _settings.Division, _settings.Accent);

    /// <summary>Выбор идёт по звуковым выходам, а после последнего стоит MIDI-нота модуля.</summary>
    private void ChangeSound(int by)
    {
        var current = _settings.Source is ClickSource.Module ? _audio.Count : _audio.FindIndex(output => output.Name == AudioName);
        var next = Math.Clamp(current + by, 0, _audio.Count);
        if (next == current)
        {
            return;
        }

        var playing = _session is not null;
        Silence();
        if (next < _audio.Count)
        {
            _settings = _settings with { Source = ClickSource.Computer, AudioOutput = _audio[next].Name };
            if (playing)
            {
                Play();
            }

            return;
        }

        _resume = playing;
        Try(_click ?? ModuleNote.ClickCandidates[0]);
    }

    private void Try(ModuleNote note)
    {
        _stage = new Adjusting();
        if (_port is null)
        {
            Resume("MIDI-выход установки не найден. Подключите модуль и откройте метроном заново.");
        }
        else if (_module.Play(_port.Id, note) is NoteSent)
        {
            _stage = new TryingModule(note);
        }
        else
        {
            Resume("Не удалось отправить ноту модулю.");
        }
    }

    private void Answer(TryingModule trying, MetronomeKey key)
    {
        switch (key)
        {
            case MetronomeKey.Confirm:
                _click = trying.Note;
                _settings = _settings with { Source = ClickSource.Module };
                _stage = new Adjusting();
                Resume(problem: null);
                break;
            case MetronomeKey.Toggle:
                Try(trying.Note);
                break;
            case MetronomeKey.Down or MetronomeKey.More:
                Try(Step(ModuleNote.ClickCandidates, trying.Note, 1));
                break;
            case MetronomeKey.Up or MetronomeKey.Less:
                Try(Step(ModuleNote.ClickCandidates, trying.Note, -1));
                break;
            case MetronomeKey.Refuse:
                _stage = new Adjusting();
                Resume(problem: null);
                break;
        }
    }

    private void Resume(string? problem)
    {
        if (_resume)
        {
            Play();
        }

        _resume = false;
        _problem = problem ?? _problem;
    }

    private void Play()
    {
        if (Target() is not { } target)
        {
            _problem = _settings.Source is ClickSource.Module ? "MIDI-выход установки не найден" : "Нет звуковых выходов";
            return;
        }

        switch (_outputs.Open(target))
        {
            case ClickReady ready:
                var metronome = new Metronome(_clock, ready.Output);
                metronome.Start(Track, _settings.Tempo, _settings.Volume);
                var stop = new CancellationTokenSource();
                _session = new Session(ready.Output, metronome, stop, Task.Run(() => metronome.RunAsync(stop.Token)));
                break;
            case ClickUnavailable unavailable:
                _problem = unavailable.Reason;
                break;
        }
    }

    private ClickTarget? Target() => _settings.Source switch
    {
        ClickSource.Module => _port is not null && _click is not null ? new ModuleClick(_port.Id, _click) : null,
        _ => AudioName is { } name ? new AudioClick(name) : null,
    };

    private void Silence()
    {
        if (_session is not { } session)
        {
            return;
        }

        _session = null;
        session.Stop.Cancel();
        session.Running.Wait();
        session.Metronome.Stop();
        session.Output.Dispose();
        session.Stop.Dispose();
    }

    private static T Step<T>(ImmutableList<T> values, T current, int by) =>
        values[Math.Clamp(Math.Max(0, values.IndexOf(current)) + by, 0, values.Count - 1)];
}
