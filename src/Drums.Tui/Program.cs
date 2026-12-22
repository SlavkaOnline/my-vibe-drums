using Drums.App;
using Drums.Infrastructure;
using Drums.Tui;
using Spectre.Console;

var clock = new StopwatchClock();
var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DrumTrainer");
var app = new TerminalApp(
    AnsiConsole.Console,
    new MidiDrumInputs(clock),
    new MidiModuleSound(),
    new JsonSettingsStore(home),
    new ConsoleKeyboard(),
    new FileLessonLibrary(home),
    new ClickOutputs(clock),
    new SqlitePracticeHistory(home),
    new MidiFiles(),
    clock,
    TimeProvider.System);
return await app.RunAsync(CliCommand.Parse(args));
