using System.Collections.Immutable;
using Drums.App;
using Drums.Core;
using Spectre.Console;

namespace Drums.Tui;

public sealed class TerminalApp(
    IAnsiConsole console,
    IDrumInputs inputs,
    IModuleSound sound,
    ISettingsStore settingsStore,
    IKeyboard keyboard,
    ILessonLibrary library)
{
    private const int Success = 0;
    private const int Failure = 1;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33);

    private static readonly ImmutableList<ModuleNote> ClickCandidates =
        [new(10, 76, 110), new(10, 77, 110), new(10, 37, 110), new(10, 56, 110), new(10, 42, 110)];

    public async Task<int> RunAsync(CliCommand command) => command switch
    {
        OpenMenu => await WithSettings(_ => MenuAsync()),
        ShowLessons => Lessons(),
        ShowDevices => Devices(),
        WatchMidi watch => await WithSettings(settings => WithInput(watch.Device, settings, MonitorAsync)),
        SetUpKit setup => await WithSettings(settings => WithInput(setup.Device, settings, input => SetUpAsync(input, settings))),
        PlayNote play => Click(play),
        ShowHelp help => Help(help),
    };

    private async Task<int> WithSettings(Func<AppSettings, Task<int>> use) => settingsStore.Load() switch
    {
        SettingsLoaded loaded => await use(loaded.Settings),
        SettingsMissing => await use(AppSettings.Default),
        SettingsBroken broken => Fail($"Не удалось прочитать {broken.Path}: {broken.Reason}. Исправьте или удалите файл."),
    };

    private async Task<int> MenuAsync()
    {
        const string lessons = "Уроки";
        const string setup = "Настройка установки";
        const string monitor = "Монитор MIDI";
        const string click = "Проверка клика через модуль";
        const string filter = "Фильтр ложных ударов";
        const string exit = "Выход";

        while (true)
        {
            var choice = console.Prompt(new SelectionPrompt<string>().Title("[bold]Тренажёр[/]").AddChoices(lessons, setup, filter, monitor, click, exit));
            switch (choice)
            {
                case lessons:
                    await RunAsync(new ShowLessons());
                    break;
                case filter:
                    await WithSettings(settings => Task.FromResult(SetUpFilter(settings)));
                    break;
                case setup:
                    await RunAsync(new SetUpKit(null));
                    break;
                case monitor:
                    await RunAsync(new WatchMidi(null));
                    break;
                case click:
                    await WithSettings(settings => Task.FromResult(CheckClick(settings)));
                    break;
                default:
                    return Success;
            }
        }
    }

    private int Lessons()
    {
        console.Write(LessonListView.Render(library.Load()));
        return Success;
    }

    private int SetUpFilter(AppSettings settings)
    {
        console.MarkupLine("Ноль выключает порог. Сколько отсеяно, видно на экране проверки в настройке установки.");
        var velocity = Ask("Не учитывать удары слабее (0-127)", settings.Filter.MinVelocity, 127);
        var retrigger = Ask("Не учитывать повтор той же зоны раньше, мс (0-1000)", settings.Filter.RetriggerMs, 1000);
        settingsStore.Save(settings with { Filter = new FilterSettings(velocity, retrigger) });
        return Success;
    }

    private int Ask(string question, int current, int max) =>
        console.Prompt(new TextPrompt<int>(question)
            .DefaultValue(current)
            .ValidationErrorMessage("[red]Нужно целое число[/]")
            .Validate(value => value >= 0 && value <= max, $"[red]Нужно число от 0 до {max}[/]"));

    private int Devices()
    {
        PrintPorts("Входы (от установки)", inputs.List());
        PrintPorts("Выходы (к модулю)", sound.List());
        return Success;
    }

    private void PrintPorts(string title, IReadOnlyList<MidiPort> ports)
    {
        console.MarkupLine($"[bold]{title}[/]");
        console.WriteLine(ports.Count == 0 ? "  нет устройств" : string.Join('\n', ports.Select(port => $"  {port.Name}")));
    }

    private int Help(ShowHelp help)
    {
        if (help.Problem is { } problem)
        {
            console.MarkupLineInterpolated($"[red]{problem}[/]");
        }

        console.WriteLine("""
            drums                             меню
            drums lessons                     список уроков и ошибки в файлах
            drums setup [устройство]          настройка установки
            drums monitor [устройство]        входящие MIDI-события
            drums devices                     список MIDI-устройств
            drums click <нота> [устройство]   сыграть ноту через модуль

            Устройство - часть его имени. Без него программа предложит выбор.
            """);
        return help.Problem is null ? Success : Failure;
    }

    private async Task<int> WithInput(string? device, AppSettings settings, Func<IDrumInput, Task<int>> use)
    {
        if (Choose(inputs.List(), device, settings.Device) is not { } port)
        {
            return Failure;
        }

        return inputs.Connect(port.Id) switch
        {
            Connected connected => await UseAndClose(connected.Input, use),
            PortNotFound => Fail($"Устройство {port.Name} уже отключено"),
            PortUnavailable unavailable => Fail($"Не удалось открыть {port.Name}: {unavailable.Reason}"),
        };
    }

    private static async Task<int> UseAndClose(IDrumInput input, Func<IDrumInput, Task<int>> use)
    {
        using (input)
        {
            return await use(input);
        }
    }

    private int Click(PlayNote play)
    {
        if (Choose(sound.List(), play.Device, remembered: null) is not { } port)
        {
            return Failure;
        }

        return sound.Play(port.Id, new ModuleNote(10, play.Note, 110)) switch
        {
            NoteSent => Success,
            PortNotFound => Fail($"Устройство {port.Name} уже отключено"),
            PortUnavailable unavailable => Fail($"Не удалось открыть {port.Name}: {unavailable.Reason}"),
        };
    }

    private MidiPort? Choose(IReadOnlyList<MidiPort> ports, string? device, string? remembered)
    {
        if (device is null && ports.FirstOrDefault(port => port.Name == remembered) is { } known)
        {
            return known;
        }

        var suitable = ports
            .Where(port => device is null || port.Name.Contains(device, StringComparison.OrdinalIgnoreCase))
            .ToList();

        switch (suitable)
        {
            case []:
                Fail(device is null ? "MIDI-устройств нет" : $"Нет устройства с именем «{device}»");
                return null;
            case [var only] when device is not null:
                return only;
            default:
                return console.Prompt(new SelectionPrompt<MidiPort>()
                    .Title("Устройство")
                    .UseConverter(port => Markup.Escape(port.Name))
                    .AddChoices(suitable));
        }
    }

    private int Fail(string problem)
    {
        console.MarkupLineInterpolated($"[red]{problem}[/]");
        return Failure;
    }

    private async Task<int> MonitorAsync(IDrumInput input)
    {
        var monitor = new LiveMonitor(input);
        var running = monitor.RunAsync();
        await console.Live(MonitorView.Render(input.Port, monitor.State)).StartAsync(async live =>
        {
            while (!running.IsCompleted && !QuitPressed())
            {
                live.UpdateTarget(MonitorView.Render(input.Port, monitor.State));
                await Task.WhenAny(running, Task.Delay(Frame));
            }

            live.UpdateTarget(MonitorView.Render(input.Port, monitor.State));
        });
        return Success;
    }

    private bool QuitPressed() => keyboard.TryRead() is ConsoleKey.Q or ConsoleKey.Escape;

    private async Task<int> SetUpAsync(IDrumInput input, AppSettings settings)
    {
        var setup = KitSetup.Start(settings.Kit, settings.Filter);
        var closed = await console.Live(KitSetupView.Render(input.Port, setup)).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                var next = setup;
                while (input.Signals.TryRead(out var signal))
                {
                    next = next.Apply(signal);
                }

                if (keyboard.TryRead() is { } pressed && ToSetupKey(pressed) is { } key)
                {
                    next = next.Press(key);
                }

                if (next != setup)
                {
                    setup = next;
                    live.UpdateTarget(KitSetupView.Render(input.Port, setup));
                }

                if (setup.Stage is SetupClosed done)
                {
                    return done;
                }

                await Task.Delay(Frame);
            }
        });

        if (closed.Save)
        {
            settingsStore.Save(settings with { Device = input.Port.Name, Kit = setup.Kit });
        }

        return Success;
    }

    private static SetupKey? ToSetupKey(ConsoleKey key) => key switch
    {
        ConsoleKey.Enter => SetupKey.Confirm,
        ConsoleKey.Tab => SetupKey.ConfirmAll,
        ConsoleKey.Spacebar => SetupKey.Replay,
        ConsoleKey.D0 or ConsoleKey.NumPad0 => SetupKey.Clear,
        ConsoleKey.DownArrow or ConsoleKey.RightArrow => SetupKey.Next,
        ConsoleKey.UpArrow or ConsoleKey.LeftArrow or ConsoleKey.Backspace => SetupKey.Previous,
        ConsoleKey.Escape => SetupKey.Leave,
        _ => null,
    };

    private int CheckClick(AppSettings settings)
    {
        console.MarkupLine("[bold]Клик через модуль[/]. Наденьте наушники модуля.");
        if (Choose(sound.List(), device: null, settings.Device) is not { } port)
        {
            return Failure;
        }

        foreach (var note in ClickCandidates)
        {
            if (sound.Play(port.Id, note) is not NoteSent)
            {
                return Fail("Не удалось отправить ноту модулю");
            }

            if (console.Confirm($"Нота {note.Note}: слышно и подходит для клика?", defaultValue: false))
            {
                settingsStore.Save(settings with { Click = note });
                console.MarkupLineInterpolated($"[green]Клик будет играть нотой {note.Note}[/]");
                return Success;
            }
        }

        console.MarkupLine("Ни одна нота не подошла. Для клика останется звук компьютера.");
        return Success;
    }
}
