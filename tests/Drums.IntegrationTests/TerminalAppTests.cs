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
    public async Task Список_устройств_показывает_установку()
    {
        using var kit = new VirtualDrumKit();

        Assert.Equal(0, await Run("devices"));
        Assert.Contains(kit.Name, _screen.Text);
    }

    [Fact]
    public async Task Монитор_показывает_удар_и_закрывается_при_отключении()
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
    public async Task Неизвестное_устройство_даёт_понятную_ошибку()
    {
        Assert.Equal(1, await Run("monitor", "нет такого"));
        Assert.Contains("Нет устройства с именем «нет такого»", _screen.Text);
    }

    [Theory]
    [InlineData("click", "200")]
    [InlineData("танцуй")]
    public async Task Ошибка_в_команде_показывает_справку(params string[] args)
    {
        Assert.Equal(1, await Run(args));
        Assert.Contains("drums devices", _screen.Text);
    }

    [Fact]
    public async Task Настройка_сохраняет_только_подтверждённое_после_переигрывания()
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
    public async Task Ошибочно_подтверждённую_зону_можно_исправить_вернувшись_назад()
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
    public async Task Отказ_от_сохранения_не_меняет_раскладку()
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
    public async Task Подтверждённое_можно_сохранить_после_обрыва_кабеля()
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
    public async Task Подтверждённая_зона_сохраняется_сразу_и_настройка_продолжается_после_закрытия()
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
    public async Task Поправка_задержки_вводится_вручную_и_сохраняется_для_выхода()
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
    public async Task Урок_играется_по_нотам_от_отсчёта_до_итога()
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
        _keyboard.Press(ConsoleKey.LeftArrow);
        await Shows("темп 199");
        _keyboard.Press(ConsoleKey.Spacebar);
        await Shows("отсчёт: 1");
        await Shows("такт 1 из 1");
        kit.Strike(49);
        var struck = System.Diagnostics.Stopwatch.StartNew();
        await Shows("Лишний удар: Крэш");
        TestContext.Current.TestOutputHelper?.WriteLine($"Отметка на экране через {struck.ElapsedMilliseconds} мс");
        await Shows("Нот 0 из 2");
        _keyboard.Press(ConsoleKey.Escape);

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Повтор_тактов_включается_на_экране_урока_и_даёт_итог_по_переходам()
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

        Assert.Equal(0, await running.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Урок_без_настройки_установки_объясняет_что_делать()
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
    public async Task Метроном_играет_через_модуль_после_подтверждения_и_запоминает_выбор()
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
    public async Task Библиотека_показывает_уроки_и_причины_ошибок()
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
    public async Task Испорченные_настройки_не_перезаписываются()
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

    private Task<int> Run(params string[] args)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(_screen),
        });
        console.Profile.Width = 200;
        console.Profile.Height = 30;
        var clock = new StopwatchClock();
        var app = new TerminalApp(console, new MidiDrumInputs(clock), new MidiModuleSound(), Settings, _keyboard, new FileLessonLibrary(_home), new ClickOutputs(clock), clock);
        return app.RunAsync(CliCommand.Parse(args));
    }
}
