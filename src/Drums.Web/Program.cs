using System.Text;
using Drums.App;
using Drums.Infrastructure;
using Drums.Web;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

Console.OutputEncoding = Encoding.UTF8;
return WebArguments.Parse(args) switch
{
    WebHelp help => Help(help),
    WebOptions options => await ServeAsync(options),
};

static int Help(WebHelp help)
{
    Console.WriteLine(help.Problem is { } problem ? $"{problem}\n\n{WebHelp.Text}" : WebHelp.Text);
    return help.Problem is null ? 0 : 1;
}

static async Task<int> ServeAsync(WebOptions options)
{
    var clock = new StopwatchClock();
    var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DrumTrainer");
    var key = WebKey.LoadOrCreate(home, options.NewKey);
    await using var app = WebServer.Build(
        new WebServices(
            clock,
            new MidiDrumInputs(clock),
            new ClickOutputs(clock),
            new MidiModuleSound(),
            new JsonSettingsStore(home),
            new FileLessonLibrary(home),
            new SqlitePracticeHistory(home),
            TimeProvider.System),
        key,
        options.Port,
        options.IsLocal);
    try
    {
        await app.StartAsync();
    }
    catch (IOException error) when (error.InnerException is AddressInUseException)
    {
        Console.Error.WriteLine($"Порт {options.Port} уже занят. Возможно, программа уже запущена. Другой порт: --port {options.Port + 1}");
        return 1;
    }

    Console.WriteLine(WebLinks.Greeting(options, options.Port, key, WebLinks.HomeAddress(), WebLinks.HomeName()));
    await app.WaitForShutdownAsync();
    if (app.Services.GetRequiredService<PracticeRoom>().ExecuteTask?.Exception is { } failure)
    {
        Console.Error.WriteLine($"Программа остановилась из-за ошибки: {failure.InnerException}");
        return 1;
    }

    return 0;
}
