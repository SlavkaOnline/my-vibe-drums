using System.Collections.Immutable;
using System.Threading.Channels;
using Drums.App;
using Drums.Core;
using Microsoft.Extensions.Hosting;

namespace Drums.Web;

/// <summary>Всё, что нужно уроку: установка, звук, уроки, настройки и история.</summary>
public sealed record WebServices(
    IClock Clock,
    IDrumInputs Inputs,
    IClickOutputs Clicks,
    IModuleSound Module,
    ISettingsStore Settings,
    ILessonLibrary Library,
    IPracticeHistory History,
    TimeProvider Time);

/// <summary>
/// Один урок на всех. Только цикл комнаты трогает <see cref="PracticeDesk"/>: просьбы устройств ждут в очереди,
/// а состояние раздаётся всем одинаковое.
/// </summary>
public sealed class PracticeRoom(WebServices services) : BackgroundService
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan Absence = TimeSpan.FromSeconds(10);

    // Место ползунка уходит 20 раз в секунду, результаты - сразу.
    private const int FramesPerPosition = 3;

    private readonly Channel<Action> _requests = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });

    private ImmutableList<WebClient> _clients = [];
    private PracticeDesk? _desk;
    private ImmutableList<LessonEntry> _lessons = [];
    private string? _problem;
    private byte[] _screen = [];
    private byte[] _state = [];
    private TimeSpan _emptySince;
    private int _frame;

    public void Join(WebClient client) => _requests.Writer.TryWrite(() =>
    {
        _clients = _clients.Add(client);
        if (_desk is null)
        {
            // Список мог измениться, пока страница была закрыта.
            _lessons = services.Library.Load();
            ShowLessons();
            return;
        }

        client.Put(Slot.Screen, _screen);
        client.Put(Slot.State, _state);
        client.Put(Slot.Position, Position(_desk));
    });

    public void Leave(WebClient client) => _requests.Writer.TryWrite(() =>
    {
        _clients = _clients.Remove(client);
        _emptySince = services.Clock.Now;
    });

    public void Send(WebCommand command) => _requests.Writer.TryWrite(() => Execute(command));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (_requests.Reader.TryRead(out var request))
                {
                    request();
                }

                PauseWhenNobodyWatches();
                Publish();
                await Task.Delay(Frame, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            // Закрытие урока дожидается записи сыгранного в историю.
            _desk?.Press(PracticeKey.Stop);
            _desk?.Dispose();
        }
    }

    private void Execute(WebCommand command)
    {
        if (command is OpenLesson open)
        {
            Open(open.Id);
            return;
        }

        if (_desk is not { State: var state } desk)
        {
            return;
        }

        switch (command)
        {
            case CloseLesson when !state.IsActive:
                desk.Dispose();
                _desk = null;
                _problem = null;
                _lessons = services.Library.Load();
                ShowLessons();
                break;
            case StartLesson when !state.IsActive:
            case PauseLesson when state.Run?.Stage is CountingIn or PlayingLesson:
            case ResumeLesson when state.Run?.Stage is Paused:
                desk.Press(PracticeKey.Toggle);
                break;
            case StopLesson when state.IsActive:
            case CloseOutcome when state.ShowsOutcome:
                desk.Press(PracticeKey.Stop);
                break;
            case SetTempo { Tempo: var tempo }:
                desk.SetTempo(tempo);
                break;
            case LoopLesson { IsOn: var isOn }:
                desk.LoopWhole(isOn);
                break;
            case RepeatWorstBar when state is { ShowsOutcome: true, Outcome.Report.WorstBar: not null }:
                desk.Press(PracticeKey.Setup);
                break;
            case PlayWholeLesson when !state.IsActive && state.Plan.IsLoop:
                if (state.ShowsOutcome)
                {
                    desk.Press(PracticeKey.Stop);
                }

                desk.Press(PracticeKey.Stop);
                break;
        }
    }

    private void Open(string id)
    {
        if (_desk?.State.IsActive is true)
        {
            return;
        }

        _lessons = services.Library.Load();
        var lesson = _lessons.Select(entry => entry is ReadyLesson ready ? ready.Lesson : null).FirstOrDefault(lesson => lesson?.Id == id);
        var settings = services.Settings.Load();
        _problem = lesson is null ? "Этого урока больше нет в папке уроков"
            : settings is SettingsBroken broken ? $"Не удалось прочитать {broken.Path}: {broken.Reason}. Исправьте или удалите файл."
            : null;
        _desk?.Dispose();
        _desk = null;
        if (_problem is not null)
        {
            ShowLessons();
            return;
        }

        _desk = new PracticeDesk(
            services.Clock, services.Inputs, services.Clicks, services.Module, services.History, services.Time,
            settings is SettingsLoaded loaded ? loaded.Settings : AppSettings.Default, lesson!);
        Show(Wire.Pack(ScoreMessage.Of(lesson!)));
    }

    private void ShowLessons() => Show(Wire.Pack(LessonsMessage.Of(_lessons, _problem)));

    private void Show(byte[] screen)
    {
        (_screen, _state) = (screen, []);
        SendAll(Slot.Screen, screen);
    }

    private void PauseWhenNobodyWatches()
    {
        if (_clients.IsEmpty && _desk?.State.Run?.Stage is CountingIn or PlayingLesson && services.Clock.Now - _emptySince >= Absence)
        {
            _desk.Press(PracticeKey.Toggle);
        }
    }

    private void Publish()
    {
        if (_desk is not { } desk)
        {
            return;
        }

        var current = desk.State;
        var state = Wire.Pack(StateMessage.Of(current));
        var isNew = !state.AsSpan().SequenceEqual(_state);
        if (isNew)
        {
            _state = state;
            SendAll(Slot.State, state);
        }

        if (isNew || (current.Run?.Stage is CountingIn or PlayingLesson && ++_frame % FramesPerPosition == 0))
        {
            SendAll(Slot.Position, Position(desk));
        }
    }

    /// <summary>Время берётся прямо перед местом: расхождение между ними стало бы ошибкой ползунка.</summary>
    private byte[] Position(PracticeDesk desk)
    {
        var at = services.Clock.Now;
        return Wire.Pack(PositionMessage.Of(desk.State, at));
    }

    private void SendAll(Slot slot, byte[] message)
    {
        foreach (var client in _clients)
        {
            client.Put(slot, message);
        }
    }
}
