using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.Tui;
using Spectre.Console;

namespace Drums.IntegrationTests;

public sealed class TerminalAppTests : IDisposable
{
    private readonly SharedScreen _screen = new();
    private readonly ScriptedKeyboard _keyboard = new();
    private readonly string _home = Directory.CreateTempSubdirectory("drums-test-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public async Task Device_list_shows_the_kit()
    {
        using var kit = new VirtualDrumKit();

        Assert.Equal(0, await Run("devices"));
        Assert.Contains(kit.Name, _screen.Text);
    }

    [Fact]
    public async Task Monitor_shows_a_hit_and_closes_on_unplug()
    {
        using var kit = new VirtualDrumKit();
        var running = Run("monitor", kit.Name);

        // Соединение открывается внутри команды, поэтому играем, пока удар не появится на экране.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!_screen.Text.Contains("нота 38") && DateTime.UtcNow < deadline)
        {
            kit.Strike(38, 90);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await kit.UnplugAsync();

        Assert.Equal(0, await running.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Contains("нота 38, сила 90, канал 10", _screen.Text);
        Assert.Contains("устройство отключено", _screen.Text);
    }

    [Fact]
    public async Task Unknown_device_gives_a_clear_error()
    {
        Assert.Equal(1, await Run("monitor", "нет такого"));
        Assert.Contains("Нет устройства с именем «нет такого»", _screen.Text);
    }

    [Theory]
    [InlineData("click", "200")]
    [InlineData("танцуй")]
    public async Task Bad_command_shows_help(params string[] args)
    {
        Assert.Equal(1, await Run(args));
        Assert.Contains("drums devices", _screen.Text);
    }

    [Fact]
    public async Task Setup_saves_only_what_was_confirmed_after_replay()
    {
        using var kit = new VirtualDrumKit();
        var running = Run("setup", kit.Name);

        await Shows("Бочка: ударьте");
        kit.Strike(99);
        await Shows("нота 99");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("пока тихо", after: "нота 99");
        kit.Strike(36);
        await Shows("нота 36");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Малый, центр: ударьте");
        kit.Strike(38);
        await Shows("нота 38");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Малый, обод: ударьте");
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Проверка");
        kit.Strike(38);
        await Shows("распознано: Малый, центр");
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Сохранить");
        _keyboard.Press(ConsoleKey.Enter);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var saved = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.Equal(kit.Name, saved.Device);
        Assert.Equal([new(36, new Pad(Drum.Kick)), new(38, new Pad(Drum.Snare))], saved.Kit.Pads);
    }

    [Fact]
    public async Task Wrongly_confirmed_zone_can_be_fixed_by_going_back()
    {
        using var kit = new VirtualDrumKit();
        var running = Run("setup", kit.Name);

        await Shows("Бочка: ударьте");
        kit.Strike(99);
        await Shows("нота 99");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Малый, центр: ударьте");
        _keyboard.Press(ConsoleKey.Backspace);
        await Shows("Сейчас назначено: нота 99", after: "Малый, центр: ударьте");
        kit.Strike(36);
        await Shows("Слышу: нота 36");
        _keyboard.Press(ConsoleKey.Enter);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Сохранить");
        _keyboard.Press(ConsoleKey.Enter);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal([new(36, new Pad(Drum.Kick))], Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings.Kit.Pads);
    }

    [Fact]
    public async Task Two_crashes_are_set_up_and_told_apart_in_a_lesson()
    {
        using var kit = new VirtualDrumKit();
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(lessons, "a.drum"), "title: Крэши\ntempo: 60\ntime: 2/4\ngrid: 8\n[1]\nCR | x--- |\nC2 | --x- |", TestContext.Current.CancellationToken);

        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Draft = new SetupDraft(DrumKit.Empty.Assign(new Pad(Drum.Crash), [49]), new Pad(Drum.Crash, Zone.Edge)),
        });
        var setup = Run("setup", kit.Name);
        await Shows("вы остановились на зоне «Крэш 1, край (edge)»");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Крэш 1, край (edge): ударьте");
        _keyboard.Press(ConsoleKey.D0);
        await Shows("Крэш 2 (bow): ударьте");
        kit.Strike(57);
        await Shows("Слышу: нота 57");
        _keyboard.Press(ConsoleKey.Enter);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Сохранить");
        _keyboard.Press(ConsoleKey.Enter);
        Assert.Equal(0, await setup.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(
            [new(49, new Pad(Drum.Crash)), new(57, new Pad(Drum.Crash2))],
            Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings.Kit.Pads);

        var playing = Run("play", "a");
        await Shows("готов");
        _keyboard.Press(ConsoleKey.Enter);
        for (var row = 0; row < 5; row++)
        {
            _keyboard.Press(ConsoleKey.DownArrow);
        }

        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("без ритма");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("жду: Крэш");
        kit.Strike(57);
        await Shows("Не тот барабан: Крэш 2");
        kit.Strike(49);
        await Shows("жду: Крэш 2");
        kit.Strike(57);
        await Shows("Разбор закончен. Неверных ударов: 1");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        Assert.Equal(0, await playing.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Declining_to_save_keeps_the_mapping()
    {
        using var kit = new VirtualDrumKit();
        var running = Run("setup", kit.Name);

        await Shows("Бочка: ударьте");
        kit.Strike(36);
        await Shows("нота 36");
        _keyboard.Press(ConsoleKey.Enter);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Сохранить");
        _keyboard.Press(ConsoleKey.D0);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var kept = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.True(kept.Kit.IsEmpty);
        Assert.Null(kept.Draft);
    }

    [Fact]
    public async Task Confirmed_zones_can_be_saved_after_cable_loss()
    {
        using var kit = new VirtualDrumKit();
        var running = Run("setup", kit.Name);

        await Shows("Бочка: ударьте");
        kit.Strike(36);
        await Shows("нота 36");
        _keyboard.Press(ConsoleKey.Enter);
        await kit.UnplugAsync();
        await Shows("отключено");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Сохранить");
        _keyboard.Press(ConsoleKey.Enter);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Single(Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings.Kit.Pads);
    }

    [Fact]
    public async Task Confirmed_zone_is_saved_at_once_and_setup_resumes_after_closing()
    {
        using var kit = new VirtualDrumKit();
        var interrupted = Run("setup", kit.Name);
        await Shows("Бочка: ударьте");
        kit.Strike(36);
        await Shows("нота 36");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Малый, центр: ударьте");

        // Терминал закрыли: программа ничего не успела сохранить на выходе.
        var left = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.True(left.Kit.IsEmpty);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.D0);
        await interrupted.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Settings.Save(left);

        var resumed = Run("setup", kit.Name);
        await Shows("Осталась незаконченная настройка");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Малый, центр: ударьте", after: "Осталась незаконченная настройка");
        kit.Strike(38);
        await Shows("Слышу: нота 38");
        _keyboard.Press(ConsoleKey.Enter);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Enter);
        await resumed.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var saved = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.Equal([new(36, new Pad(Drum.Kick)), new(38, new Pad(Drum.Snare))], saved.Kit.Pads);
        Assert.Null(saved.Draft);
    }

    [Fact]
    public async Task Latency_is_entered_by_hand_and_saved_per_output()
    {
        using var kit = new VirtualDrumKit();
        Settings.Save(AppSettings.Default with { Device = kit.Name, Metronome = MetronomeSettings.Default with { AudioOutput = "Мой выход" } });
        var running = Run("latency");

        await Shows("Калибровка задержки");
        _keyboard.Press(ConsoleKey.RightArrow);
        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("2 мс");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(2, Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings.LatencyMs("Мой выход"));
    }

    [Fact]
    public async Task Lesson_plays_from_count_in_to_result()
    {
        using var kit = new VirtualDrumKit();
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(lessons, "a.drum"),
            "title: Мой бит\ntempo: 200\ntime: 2/4\ngrid: 8\n[1]\nSD | x-x- |",
            TestContext.Current.CancellationToken);

        // Клик идёт нотой в виртуальный модуль, чтобы тест не шумел.
        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]).Assign(new Pad(Drum.Crash), [49]),
            Click = new ModuleNote(10, 76, 110),
            Metronome = MetronomeSettings.Default with { Source = ClickSource.Module },
        });
        var running = Run("play", "a");

        await Shows("готов");
        _keyboard.Type('-');
        await Shows("темп 199");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("отсчёт: 1");
        await Shows("такт 1 из 1");
        kit.Strike(49);
        var struck = System.Diagnostics.Stopwatch.StartNew();
        await Shows("Лишний удар: Крэш");
        TestContext.Current.TestOutputHelper?.WriteLine($"Отметка на экране через {struck.ElapsedMilliseconds} мс");
        await Shows("Нот 0 из 2");
        await Shows("Ошибки: пропусков");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));

        // Другой запуск приложения видит сыгранное в истории и в списке уроков.
        Assert.Equal(0, await Run("history"));
        Assert.Matches("Мой бит.*199.*весь урок.*0%", _screen.Text);
        Assert.Equal(0, await Run("lessons"));
        Assert.Matches("Мой бит.*0%, темп 199", _screen.Text);
    }

    [Fact]
    public async Task Loop_is_enabled_on_the_lesson_screen_and_reports_seams()
    {
        using var kit = new VirtualDrumKit();
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(lessons, "a.drum"),
            "title: Мой бит\ntempo: 200\ntime: 2/4\ngrid: 8\n[1-2]\nSD | x-x- |",
            TestContext.Current.CancellationToken);
        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]),
            Click = new ModuleNote(10, 76, 110),
            Metronome = MetronomeSettings.Default with { Source = ClickSource.Module },
        });
        var running = Run("play", "a");

        await Shows("готов");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("Повтор тактов");
        _keyboard.Press(ConsoleKey.DownArrow);
        _keyboard.Press(ConsoleKey.DownArrow);
        _keyboard.Press(ConsoleKey.DownArrow);
        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("Сколько проходов");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("проход 3");
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Переход к началу: чисто 0 из");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bars_are_picked_on_the_notes_and_tempo_changes_while_playing()
    {
        using var kit = new VirtualDrumKit();
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(lessons, "a.drum"),
            "title: Мой бит\ntempo: 200\ntime: 2/4\ngrid: 8\n[1-4]\nSD | x-x- |",
            TestContext.Current.CancellationToken);
        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]),
            Click = new ModuleNote(10, 76, 110),
            Metronome = MetronomeSettings.Default with { Source = ClickSource.Module },
        });
        var running = Run("play", "a");

        await Shows("готов");
        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("темп 201");
        _keyboard.Press(ConsoleKey.LeftArrow);
        _keyboard.Press(ConsoleKey.RightArrow, shift: true);
        _keyboard.Press(ConsoleKey.RightArrow, shift: true);
        await Shows("будет только такт 2");
        _keyboard.Type('ъ');
        await Shows("будут такты 2-3");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("проход 1");
        _keyboard.Type('-');
        await Shows("темп 200 → 199");
        await Shows("темп 199 (100%)", after: "темп 200 → 199");
        _keyboard.Press(ConsoleKey.Escape);
        await Shows("Такты");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Waiting_for_notes_moves_on_correct_hits_and_does_not_change_the_lesson_result()
    {
        using var kit = new VirtualDrumKit();
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(lessons, "a.drum"),
            "title: Мой бит\ntempo: 200\ntime: 2/4\ngrid: 8\n[1]\nSD | --x- |\nBD | x-x- |",
            TestContext.Current.CancellationToken);

        // Выхода для клика нет: в этом режиме он не нужен.
        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]).Assign(new Pad(Drum.Kick), [36]).Assign(new Pad(Drum.Crash), [49]),

            // Тест бьёт по бочке чаще, чем может человек.
            Filter = new FilterSettings(0, 0),
        });
        var running = Run("play", "a");

        await Shows("готов");
        _keyboard.Press(ConsoleKey.Enter);
        for (var row = 0; row < 5; row++)
        {
            _keyboard.Press(ConsoleKey.DownArrow);
        }

        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("без ритма");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("жду: Бочка");
        kit.Strike(49);
        await Shows("Не тот барабан: Крэш");
        kit.Strike(36);
        await Shows("жду: Малый, Бочка");
        kit.Strike(38);
        kit.Strike(36);
        await Shows("Разбор закончен. Неверных ударов: 1");
        _keyboard.Press(ConsoleKey.Escape);
        _keyboard.Press(ConsoleKey.Escape);
        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));

        Assert.Equal(0, await Run("history"));
        Assert.Matches("Мой бит.*разбор нот", _screen.Text);
        Assert.Equal(0, await Run("lessons"));
        Assert.Matches("Мой бит.*не сыгран", _screen.Text);
    }

    [Fact]
    public async Task Lesson_without_kit_setup_explains_what_to_do()
    {
        var running = Run("play", "01-single-strokes");

        await Shows("Не настроены: Малый, Бочка");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("Сначала пройдите настройку установки");
        _keyboard.Press(ConsoleKey.Tab);
        _keyboard.Press(ConsoleKey.UpArrow);
        await Shows("уровень: средний");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var saved = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.False(saved.ShowLegend);
        Assert.Equal(HitLevel.Medium, saved.Level);
    }

    [Fact]
    public async Task Metronome_plays_through_module_once_confirmed_and_remembers_it()
    {
        using var kit = new VirtualDrumKit();
        var lastOutput = new ClickOutputs(new StopwatchClock()).AudioOutputs().LastOrDefault()?.Name;
        var initial = MetronomeSettings.Default with { AudioOutput = lastOutput };
        Settings.Save(AppSettings.Default with { Device = kit.Name, Metronome = initial });
        var running = Run("metronome");

        await Shows("Темп");
        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("81");
        for (var row = 0; row < 6; row++)
        {
            _keyboard.Press(ConsoleKey.DownArrow);
        }

        // Модуль стоит в списке после всех звуковых выходов.
        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("Модуль сыграл ноту 76");
        _keyboard.Press(ConsoleKey.DownArrow);
        await Shows("Модуль сыграл ноту 77");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("MIDI-нота 77, играет модуль");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("такт 1");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var saved = Assert.IsType<SettingsLoaded>(Settings.Load().Value).Settings;
        Assert.Equal(initial with { Tempo = 81, Source = ClickSource.Module }, saved.Metronome);
        Assert.Equal(77, saved.Click?.Note);
        Assert.Equal(kit.Name, saved.Device);
    }

    [Fact]
    public async Task Lesson_takes_the_whole_terminal_and_gives_it_back()
    {
        const string enter = "\e[?1049h";
        const string leave = "\e[?1049l";
        var running = Run(AnsiSupport.Yes, "play", "00-quarter-strokes");

        await Shows("Не настроены");
        Assert.StartsWith(enter, _screen.Text);
        Assert.DoesNotContain(leave, _screen.Text);
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.EndsWith(leave, _screen.Text);

        // Ошибка должна остаться в терминале, поэтому отдельный экран не открывается.
        Assert.Equal(1, await Run(AnsiSupport.Yes, "play", "нет такого"));
        Assert.Single(_screen.Text.Split(enter)[1..]);
        Assert.Contains("Нет урока с id", _screen.Text[_screen.Text.LastIndexOf(leave, StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task Library_shows_lessons_and_error_reasons()
    {
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(Path.Combine(lessons, "a.drum"), "title: Мой бит\ntempo: 90\ntime: 3/4\n[1]", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(lessons, "b.drum"), "title: Б\ntempo: 1\ntime: 4/4\n[1]", TestContext.Current.CancellationToken);

        Assert.Equal(0, await Run("lessons"));

        var row = Assert.Single(_screen.Text.Split('\n'), line => line.Contains("Мой бит"));
        Assert.Matches("90.*3/4.*свой.*не сыгран", row);
        Assert.Contains("b.drum, строка 2: темп должен быть от 30 до 240", _screen.Text);
    }

    [Fact]
    public async Task Imported_file_shows_losses_and_never_overwrites_silently()
    {
        var lessons = Directory.CreateDirectory(Path.Combine(_home, "lessons")).FullName;
        await File.WriteAllTextAsync(Path.Combine(lessons, "бит.drum"), "title: Старый\ntempo: 90\ntime: 4/4\n[1]", TestContext.Current.CancellationToken);
        var source = Path.Combine(_home, "бит.mid");
        SampleMidi.Write(source, SampleMidi.Track("Ударные", 9, (0, 36), (480, 38), (960, 56)));
        var running = Run("import", source);

        await Shows("пропущена нота 56, ударов: 1");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("бит.drum уже есть");
        _keyboard.Press(ConsoleKey.Escape);

        // Ноту без соответствия можно назначить на том же экране, она последняя в списке.
        for (var row = 0; row < 10; row++)
        {
            _keyboard.Press(ConsoleKey.DownArrow);
        }

        _keyboard.Press(ConsoleKey.RightArrow);
        await Shows("Всё перенесено без потерь");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("«бит 2»");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("готов");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.StartsWith("title: Старый", await File.ReadAllTextAsync(Path.Combine(lessons, "бит.drum"), TestContext.Current.CancellationToken));
        Assert.Equal(
            [Drum.Kick, Drum.Snare, Drum.Kick],
            Saved("бит-2").Bars.Single().Notes.Select(note => note.Pad.Drum));
    }

    [Fact]
    public async Task Groove_is_recorded_from_the_kit_and_becomes_a_lesson()
    {
        using var kit = new VirtualDrumKit();
        Settings.Save(AppSettings.Default with
        {
            Device = kit.Name,
            Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [38]),
            Click = new ModuleNote(10, 76, 110),
            Metronome = MetronomeSettings.Default with { Source = ClickSource.Module, Tempo = 200, Time = new TimeSignature(2, 4) },
        });
        var running = Run("record");

        await Shows("Сколько тактов");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("отсчёт");
        await Shows("такт 1 из 2");
        kit.Strike(38);
        await Shows("ударов: 1");
        await Shows("Название");
        for (var letter = 0; letter < 30; letter++)
        {
            _keyboard.Press(ConsoleKey.Backspace);
        }

        foreach (var letter in "Мой бит")
        {
            _keyboard.Type(letter);
        }

        await Shows("Мой бит");
        _keyboard.Press(ConsoleKey.Enter);
        await Shows("готов");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var lesson = Saved("мой-бит");
        Assert.Equal(("Мой бит", 200, 2), (lesson.Title, lesson.Tempo, lesson.Bars.Count));
        Assert.Equal(Drum.Snare, Assert.Single(lesson.Bars.SelectMany(bar => bar.Notes)).Pad.Drum);
    }

    private Lesson Saved(string id) =>
        new FileLessonLibrary(_home).Load().Select(entry => entry is ReadyLesson ready ? ready.Lesson : null).Single(lesson => lesson?.Id == id)!;

    [Fact]
    public async Task Broken_settings_are_not_overwritten()
    {
        var path = Path.Combine(_home, "settings.json");
        await File.WriteAllTextAsync(path, "{ сломано", TestContext.Current.CancellationToken);

        Assert.Equal(1, await Run("setup"));

        Assert.Contains("settings.json", _screen.Text);
        Assert.Equal("{ сломано", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private JsonSettingsStore Settings => new(_home);

    /// <summary>Ждёт, пока текст появится на экране, при необходимости после другого текста.</summary>
    private async Task Shows(string text, string? after = null)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline)
        {
            var screen = _screen.Text;
            var from = after is null ? 0 : screen.LastIndexOf(after, StringComparison.Ordinal);
            if (from >= 0 && screen.IndexOf(text, from, StringComparison.Ordinal) >= 0)
            {
                return;
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Fail($"На экране не появилось «{text}». Последнее: {_screen.Text[^Math.Min(1500, _screen.Text.Length)..]}");
    }

    private Task<int> Run(params string[] args) => Run(AnsiSupport.No, args);

    private Task<int> Run(AnsiSupport ansi, params string[] args)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = ansi,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(_screen),
        });
        console.Profile.Width = 200;
        console.Profile.Height = 30;
        var clock = new StopwatchClock();
        var app = new TerminalApp(console, new MidiDrumInputs(clock), new MidiModuleSound(), Settings, _keyboard, new FileLessonLibrary(_home), new ClickOutputs(clock), new SqlitePracticeHistory(_home), new MidiFiles(), clock, TimeProvider.System);
        return app.RunAsync(CliCommand.Parse(args));
    }
}
