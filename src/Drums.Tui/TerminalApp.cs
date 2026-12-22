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
    ILessonLibrary library,
    IClickOutputs clicks,
    IPracticeHistory history,
    IMidiFiles midiFiles,
    IClock clock,
    TimeProvider time)
{
    private const int Success = 0;
    private const int Failure = 1;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan PracticeFrame = TimeSpan.FromMilliseconds(16);

    private readonly FullScreen _screen = new(console);

    // Сообщение, которое стёрлось бы вместе с экраном. Показывается на следующем.
    private string? _notice;

    public async Task<int> RunAsync(CliCommand command) => command switch
    {
        OpenMenu => await WithSettings(_ => MenuAsync()),
        ShowLessons => Lessons(),
        PlayLesson play => await WithSettings(settings => PlayAsync(play.Id, settings)),
        ShowHistory show => History(show.LessonId),
        ShowDevices => Devices(),
        WatchMidi watch => await WithSettings(settings => WithInput(watch.Device, settings, MonitorAsync)),
        SetUpKit setup => await WithSettings(settings => WithInput(setup.Device, settings, input => SetUpAsync(input, settings))),
        OpenMetronome => await WithSettings(MetronomeAsync),
        CalibrateLatency => await WithSettings(settings => WithInput(null, settings, input => CalibrateAsync(input, settings))),
        RecordLesson => await WithSettings(RecordAsync),
        ImportMidi import => await ImportAsync(import.Path),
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
        const string record = "Записать свой урок";
        const string import = "Импорт .mid";
        const string past = "История";
        const string setup = "Настройка установки";
        const string monitor = "Монитор MIDI";
        const string metronome = "Метроном";
        const string latency = "Калибровка задержки";
        const string filter = "Фильтр ложных ударов";
        const string exit = "Выход";

        using var screen = _screen.Open();
        while (true)
        {
            NextScreen();
            MenuArt.For(console.Profile.Width, console.Profile.Height).ForEach(console.MarkupLine);
            var choice = console.Prompt(new SelectionPrompt<string>().Title("[bold]Тренажёр[/]").AddChoices(lessons, record, import, past, metronome, setup, latency, filter, monitor, exit));
            switch (choice)
            {
                case lessons:
                    await ChooseLessonAsync();
                    break;
                case record:
                    await RunAsync(new RecordLesson());
                    break;
                case import:
                    await RunAsync(new ImportMidi(null));
                    break;
                case past:
                    ChooseHistory();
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
                case latency:
                    await RunAsync(new CalibrateLatency());
                    break;
                case metronome:
                    await RunAsync(new OpenMetronome());
                    break;
                default:
                    return Success;
            }
        }
    }

    private int Lessons()
    {
        var entries = library.Load();
        console.Write(LessonListView.Render(entries, LastPractices(Ready(entries))));
        return Success;
    }

    private static List<Lesson> Ready(IEnumerable<LessonEntry> entries) =>
        [.. entries.Select(entry => entry is ReadyLesson ready ? ready.Lesson : null).OfType<Lesson>()];

    /// <summary>Последняя тренировка каждого урока с нынешними нотами.</summary>
    private Dictionary<string, PastPractice> LastPractices(List<Lesson> lessons)
    {
        var practices = Practices(null) ?? [];
        var last = new Dictionary<string, PastPractice>();
        foreach (var lesson in lessons)
        {
            var hash = lesson.ContentHash();
            if (practices.FirstOrDefault(practice => practice.LessonId == lesson.Id && practice.ContentHash == hash && practice.Kind is not PracticeKind.Wait) is { } found)
            {
                last[lesson.Id] = found;
            }
        }

        return last;
    }

    /// <summary>Нет, если историю прочитать не удалось. Причина уже показана.</summary>
    private IReadOnlyList<PastPractice>? Practices(string? lessonId)
    {
        switch (history.Load(lessonId))
        {
            case HistoryLoaded loaded:
                return loaded.Practices;
            case HistoryUnavailable unavailable:
                Fail($"История недоступна: {unavailable.Reason}");
                return null;
            default:
                return null;
        }
    }

    private int History(string? lessonId)
    {
        if (Practices(lessonId) is not { } practices)
        {
            return Failure;
        }

        console.Write(HistoryView.Render(practices, Ready(library.Load()), HistoryRows()));
        return Success;
    }

    private void ChooseHistory()
    {
        while (true)
        {
            NextScreen();
            if (Practices(null) is not { Count: > 0 } practices)
            {
                if (_notice is null)
                {
                    console.WriteLine("Пока ничего не сыграно");
                    WaitForKey();
                }

                return;
            }

            var played = practices.DistinctBy(practice => practice.LessonId).ToList();
            var all = new HistoryPick("Все уроки", null);
            var back = new HistoryPick("Назад", null);
            var choice = console.Prompt(new SelectionPrompt<HistoryPick>()
                .Title("[bold]История[/]")
                .PageSize(15)
                .MoreChoicesText("[grey]ниже есть ещё[/]")
                .UseConverter(pick => Markup.Escape(pick.Title))
                .AddChoices([all, .. played.Select(practice => new HistoryPick(practice.Title, practice.LessonId)), back]));
            if (ReferenceEquals(choice, back))
            {
                return;
            }

            NextScreen();
            History(choice.LessonId);
            WaitForKey();
        }
    }

    private sealed record HistoryPick(string Title, string? LessonId);

    /// <param name="Lesson">Нет у пункта «Назад».</param>
    private sealed record LessonPick(Lesson? Lesson);

    private async Task ChooseLessonAsync()
    {
        while (true)
        {
            NextScreen();

            // Уроки перечитываются каждый раз: файл могли поправить, пока приложение открыто.
            var entries = library.Load();
            if (LessonListView.Problems(entries) is { } problems)
            {
                console.Write(problems);
            }

            var lessons = Ready(entries);
            var last = LastPractices(lessons);
            var choice = console.Prompt(new SelectionPrompt<LessonPick>()
                .Title("[bold]Уроки[/]")
                .PageSize(15)
                .MoreChoicesText("[grey]ниже есть ещё[/]")
                .UseConverter(pick => pick.Lesson is { } lesson ? LessonListView.Line(lesson, last.GetValueOrDefault(lesson.Id)) : "Назад")
                .AddChoices(lessons.Append(null).Select(lesson => new LessonPick(lesson))));
            if (choice.Lesson is not { } chosen)
            {
                return;
            }

            await WithSettings(settings => PlayAsync(chosen, settings));
        }
    }

    private async Task<int> PlayAsync(string id, AppSettings settings)
    {
        var found = library.Load().Select(entry => entry is ReadyLesson ready ? ready.Lesson : null).FirstOrDefault(lesson => lesson?.Id == id);
        return found is null ? Fail($"Нет урока с id «{id}»") : await PlayAsync(found, settings);
    }

    private async Task<int> PlayAsync(Lesson lesson, AppSettings settings)
    {
        using var desk = new PracticeDesk(clock, inputs, clicks, sound, history, time, settings, lesson);
        var view = new PracticeView(lesson, console.Profile.Capabilities.Unicode ? ScoreGlyphs.Unicode : ScoreGlyphs.Ascii);
        var shown = Draw();
        using var screen = _screen.Open();
        await console.Live(shown).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                while (keyboard.TryRead() is { } info)
                {
                    var pressed = info.Key;
                    if (pressed is ConsoleKey.Escape && desk.State is { IsActive: false, Selected: null, ShowsOutcome: false, Plan.IsLoop: false })
                    {
                        return;
                    }

                    if (pressed is >= ConsoleKey.D1 and <= ConsoleKey.D4)
                    {
                        desk.CountIn(pressed - ConsoleKey.D0);
                    }
                    else if (ToPracticeKey(info) is { } key)
                    {
                        desk.Press(key);
                    }
                }

                // Терминал получает только изменившиеся кадры.
                var next = Draw();
                if (!next.Equals(shown))
                {
                    shown = next;
                    live.UpdateTarget(shown);
                }

                await Task.Delay(PracticeFrame);
            }
        });

        if (desk.Settings != settings)
        {
            settingsStore.Save(desk.Settings);
        }

        return Success;

        CellCanvas Draw() => view.Render(desk.State, console.Profile.Width, console.Profile.Height - 1);
    }

    private static PracticeKey? ToPracticeKey(ConsoleKeyInfo info) => info switch
    {
        // «=» - та же клавиша, что «+», но без Shift.
        { KeyChar: '+' or '=' } => PracticeKey.Faster,
        { KeyChar: '-' or '_' } => PracticeKey.Slower,

        // Те же две клавиши в русской раскладке.
        { KeyChar: '[' or 'х' or 'Х' } => PracticeKey.Narrow,
        { KeyChar: ']' or 'ъ' or 'Ъ' } => PracticeKey.Widen,
        { Key: ConsoleKey.RightArrow } when info.Modifiers.HasFlag(ConsoleModifiers.Shift) => PracticeKey.Forward,
        { Key: ConsoleKey.LeftArrow } when info.Modifiers.HasFlag(ConsoleModifiers.Shift) => PracticeKey.Back,
        _ => ToPracticeKey(info.Key),
    };

    private static PracticeKey? ToPracticeKey(ConsoleKey key) => key switch
    {
        ConsoleKey.Spacebar => PracticeKey.Toggle,
        ConsoleKey.LeftArrow => PracticeKey.Left,
        ConsoleKey.RightArrow => PracticeKey.Right,
        ConsoleKey.UpArrow => PracticeKey.Up,
        ConsoleKey.DownArrow => PracticeKey.Down,
        ConsoleKey.Enter => PracticeKey.Setup,
        ConsoleKey.Tab => PracticeKey.Legend,
        ConsoleKey.Escape => PracticeKey.Stop,
        _ => null,
    };

    private int SetUpFilter(AppSettings settings)
    {
        NextScreen();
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
            drums metronome                   метроном и проверка клика
            drums latency                     калибровка задержки
            drums play <урок>                 сыграть урок по его id
            drums history [урок]              сыгранное и прогресс
            drums record                      записать урок с установки
            drums import [файл.mid]           сделать урок из MIDI-файла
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
                NextScreen();
                return console.Prompt(new SelectionPrompt<MidiPort>()
                    .Title("Устройство")
                    .UseConverter(port => Markup.Escape(port.Name))
                    .AddChoices(suitable));
        }
    }

    private int Fail(string problem)
    {
        if (_screen.IsOpen)
        {
            _notice = problem;
        }
        else
        {
            console.MarkupLineInterpolated($"[red]{problem}[/]");
        }

        return Failure;
    }

    /// <summary>Очищает экран и показывает сообщение с прошлого.</summary>
    private void NextScreen()
    {
        _screen.Clear();
        if (_notice is { } notice)
        {
            console.MarkupLineInterpolated($"[red]{notice}[/]");
            _notice = null;
        }
    }

    private void WaitForKey()
    {
        console.MarkupLine("[grey]любая клавиша - назад[/]");
        while (keyboard.TryRead() is null)
        {
            Thread.Sleep(Frame);
        }
    }

    /// <summary>На отдельном экране нет прокрутки, а в узком окне строка таблицы занимает до двух строк.</summary>
    private int HistoryRows() => _screen.IsOpen
        ? Math.Clamp((console.Profile.Height - 7) / (console.Profile.Width < 120 ? 2 : 1), 1, HistoryView.MaxRows)
        : HistoryView.MaxRows;

    private async Task<int> MonitorAsync(IDrumInput input)
    {
        var monitor = new LiveMonitor(input);
        var running = monitor.RunAsync();
        using (_screen.Open())
        {
            await console.Live(MonitorView.Render(input.Port, monitor.State)).StartAsync(async live =>
            {
                while (!running.IsCompleted && !QuitPressed())
                {
                    live.UpdateTarget(MonitorView.Render(input.Port, monitor.State));
                    await Task.WhenAny(running, Task.Delay(Frame));
                }

                live.UpdateTarget(MonitorView.Render(input.Port, monitor.State));
            });
        }

        if (running.IsCompleted)
        {
            Fail("Монитор закрыт: устройство отключено");
        }

        return Success;
    }

    private bool QuitPressed() => keyboard.TryRead()?.Key is ConsoleKey.Q or ConsoleKey.Escape;

    private async Task<int> SetUpAsync(IDrumInput input, AppSettings settings)
    {
        var setup = KitSetup.Start(settings.Kit, settings.Filter, settings.Draft);
        using var screen = _screen.Open();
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

                if (keyboard.TryRead() is { Key: var pressed } && ToSetupKey(pressed) is { } key)
                {
                    next = next.Press(key);
                }

                if (next != setup)
                {
                    // Каждая подтверждённая зона переживает внезапное закрытие терминала.
                    if (next.Draft != setup.Draft && next.Stage is not SetupClosed { Save: true })
                    {
                        settingsStore.Save(settings with { Draft = next.Draft });
                    }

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
            settingsStore.Save(settings with { Device = input.Port.Name, Kit = setup.Kit, Draft = null });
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

    private async Task<int> MetronomeAsync(AppSettings settings)
    {
        using var desk = new MetronomeDesk(clock, clicks, sound, settings);
        var state = desk.State;
        using var screen = _screen.Open();
        await console.Live(MetronomeView.Render(state)).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                while (keyboard.TryRead() is { Key: var pressed })
                {
                    if (pressed is ConsoleKey.Escape && desk.State.Stage is Adjusting)
                    {
                        state = desk.State;
                        return;
                    }

                    if (ToMetronomeKey(pressed) is { } key)
                    {
                        desk.Press(key);
                    }
                }

                var next = desk.State;
                if (next != state)
                {
                    state = next;
                    live.UpdateTarget(MetronomeView.Render(state));
                }

                await Task.Delay(Frame);
            }
        });

        if (state.Settings != settings.Metronome || state.Click != settings.Click)
        {
            settingsStore.Save(settings with { Metronome = state.Settings, Click = state.Click });
        }

        return Success;
    }

    private async Task<int> RecordAsync(AppSettings settings)
    {
        using var screen = _screen.Open();
        string? saved = null;
        using (var desk = new RecordDesk(clock, inputs, clicks, sound, time, settings))
        {
            while (saved is null)
            {
                if (await PlayTakeAsync(desk) is not { } take)
                {
                    return Success;
                }

                saved = await ReviewAsync(take);
                desk.Discard();
            }
        }

        return await WithSettings(current => PlayAsync(saved, current));
    }

    /// <returns>Нет, если игрок ушёл с экрана.</returns>
    private async Task<Take?> PlayTakeAsync(RecordDesk desk)
    {
        NextScreen();
        var state = desk.State;
        return await console.Live(RecordView.Render(state)).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                while (keyboard.TryRead() is { Key: var pressed })
                {
                    if (pressed is ConsoleKey.Escape && desk.State.Run is null)
                    {
                        return null;
                    }

                    if (ToRecordKey(pressed) is { } key && (pressed is not ConsoleKey.Escape || desk.State.Run is not null))
                    {
                        desk.Press(key);
                    }
                }

                var next = desk.State;
                if (next.Take is { } take)
                {
                    return take;
                }

                if (next != state)
                {
                    state = next;
                    live.UpdateTarget(RecordView.Render(state));
                }

                await Task.Delay(Frame);
            }
        });
    }

    private async Task<int> ImportAsync(string? path)
    {
        using var screen = _screen.Open();
        if ((path ?? await AskPathAsync()) is not { Length: > 0 } file)
        {
            return Success;
        }

        return midiFiles.Read(file) switch
        {
            SongUnreadable unreadable => Refuse(unreadable.Reason),
            SongRead read => MidiImport.Read(read.Song) switch
            {
                ImportRefused refused => Refuse(refused.Reason),
                Take take => await ReviewAsync(take) is { } saved ? await WithSettings(settings => PlayAsync(saved, settings)) : Success,
            },
        };

        // Команда должна оставить причину в терминале, когда её экран закроется.
        int Refuse(string reason)
        {
            screen.Dispose();
            return Fail($"Не удалось импортировать {file}: {reason}");
        }
    }

    private async Task<string?> AskPathAsync()
    {
        NextScreen();
        var typed = "";
        return await console.Live(Render()).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                var before = typed;
                while (keyboard.TryRead() is { } info)
                {
                    switch (info.Key)
                    {
                        case ConsoleKey.Escape:
                            return null;
                        case ConsoleKey.Enter:
                            return PastedPath.Clean(typed);
                        case ConsoleKey.Backspace:
                            typed = typed.Length > 0 ? typed[..^1] : typed;
                            break;
                        case var _ when !char.IsControl(info.KeyChar):
                            typed += info.KeyChar;
                            break;
                    }
                }

                if (typed != before)
                {
                    live.UpdateTarget(Render());
                }

                await Task.Delay(Frame);
            }
        });

        Rows Render() => new(
            new Markup("[bold]Импорт .mid[/]"),
            new Text("Перетащите файл в это окно или введите путь:"),
            new Text(""),
            new Text($"> {typed}_"),
            new Text(""),
            new Markup("[grey]Enter - открыть, Esc - назад[/]"));
    }

    /// <returns>Идентификатор сохранённого урока. Нет, если от него отказались.</returns>
    private async Task<string?> ReviewAsync(Take take)
    {
        NextScreen();
        var desk = new ReviewDesk(library, take);
        var view = new ReviewView(console.Profile.Capabilities.Unicode ? ScoreGlyphs.Unicode : ScoreGlyphs.Ascii);
        var shown = Draw();
        return await console.Live(shown).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                while (keyboard.TryRead() is { } info)
                {
                    if (ToReviewKey(info.Key) is { } key)
                    {
                        desk.Press(key);
                    }
                    else if (!char.IsControl(info.KeyChar))
                    {
                        desk.Type(info.KeyChar);
                    }

                    switch (desk.State.Stage)
                    {
                        case DraftSaved saved:
                            return saved.LessonId;
                        case DraftDiscarded:
                            return null;
                    }
                }

                var next = Draw();
                if (!next.Equals(shown))
                {
                    shown = next;
                    live.UpdateTarget(shown);
                }

                await Task.Delay(Frame);
            }
        });

        CellCanvas Draw() => view.Render(desk.State, console.Profile.Width, console.Profile.Height - 1);
    }

    private static RecordKey? ToRecordKey(ConsoleKey key) => key switch
    {
        ConsoleKey.UpArrow => RecordKey.Up,
        ConsoleKey.DownArrow => RecordKey.Down,
        ConsoleKey.LeftArrow => RecordKey.Less,
        ConsoleKey.RightArrow => RecordKey.More,
        ConsoleKey.Spacebar or ConsoleKey.Escape => RecordKey.Toggle,
        _ => null,
    };

    private static ReviewKey? ToReviewKey(ConsoleKey key) => key switch
    {
        ConsoleKey.UpArrow => ReviewKey.Up,
        ConsoleKey.DownArrow => ReviewKey.Down,
        ConsoleKey.LeftArrow => ReviewKey.Less,
        ConsoleKey.RightArrow => ReviewKey.More,
        ConsoleKey.Enter => ReviewKey.Confirm,
        ConsoleKey.Tab => ReviewKey.Switch,
        ConsoleKey.Backspace => ReviewKey.Erase,
        ConsoleKey.Escape => ReviewKey.Leave,
        _ => null,
    };

    private async Task<int> CalibrateAsync(IDrumInput input, AppSettings settings)
    {
        using var desk = new CalibrationDesk(clock, input, clicks, sound, settings);
        var state = desk.State;
        using var screen = _screen.Open();
        await console.Live(CalibrationView.Render(state)).StartAsync(async live =>
        {
            live.Refresh();
            while (true)
            {
                desk.Refresh();
                while (keyboard.TryRead() is { Key: var pressed })
                {
                    if (pressed is ConsoleKey.Escape)
                    {
                        return;
                    }

                    if (ToCalibrationKey(pressed) is { } key)
                    {
                        desk.Press(key);
                    }
                }

                var next = desk.State;
                if (next != state)
                {
                    state = next;
                    live.UpdateTarget(CalibrationView.Render(state));
                }

                await Task.Delay(Frame);
            }
        });

        if (desk.Settings.LatencyMs(state.Output) != settings.LatencyMs(state.Output))
        {
            settingsStore.Save(desk.Settings);
        }

        return Success;
    }

    private static CalibrationKey? ToCalibrationKey(ConsoleKey key) => key switch
    {
        ConsoleKey.LeftArrow => CalibrationKey.Less,
        ConsoleKey.RightArrow => CalibrationKey.More,
        ConsoleKey.Spacebar => CalibrationKey.Toggle,
        ConsoleKey.Enter => CalibrationKey.Accept,
        _ => null,
    };

    private static MetronomeKey? ToMetronomeKey(ConsoleKey key) => key switch
    {
        ConsoleKey.UpArrow => MetronomeKey.Up,
        ConsoleKey.DownArrow => MetronomeKey.Down,
        ConsoleKey.LeftArrow => MetronomeKey.Less,
        ConsoleKey.RightArrow => MetronomeKey.More,
        ConsoleKey.Spacebar => MetronomeKey.Toggle,
        ConsoleKey.Enter => MetronomeKey.Confirm,
        ConsoleKey.D0 or ConsoleKey.NumPad0 or ConsoleKey.Escape => MetronomeKey.Refuse,
        _ => null,
    };
}
