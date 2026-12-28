using Drums.App;
using Drums.Core;
using Drums.TestKit;
using Drums.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Drums.IntegrationTests;

/// <summary>Настоящий веб-сервер, к которому вместо установки и звука подключены заглушки.</summary>
internal sealed class WebStand : IAsyncDisposable
{
    public const string Kit = "NUX DM-310 MIDI-IN";
    public const int Snare = 38;
    public const int Kick = 36;
    public const int HiHat = 42;

    public static readonly AppSettings Settings = AppSettings.Default with
    {
        Device = Kit,
        Kit = DrumKit.Empty.Assign(new Pad(Drum.Snare), [Snare]).Assign(new Pad(Drum.Kick), [Kick]).Assign(new Pad(Drum.HiHat), [HiHat]),
    };

    private WebApplication? _app;

    public WebStand(IClock clock, params Lesson[] lessons)
    {
        Clock = clock;
        Inputs = new StubDrumInputs(clock, Kit);
        Clicks = new StubClickOutputs(clock, "NUX DM-310");
        Lessons = new MemoryLessons([.. lessons.Select(lesson => (LessonEntry)new ReadyLesson($"{lesson.Id}.drum", lesson))]);
    }

    public IClock Clock { get; }

    public StubDrumInputs Inputs { get; }

    public StubClickOutputs Clicks { get; }

    public MemoryHistory History { get; } = new();

    public MemorySettings Store { get; } = new(new SettingsLoaded(Settings));

    public MemoryLessons Lessons { get; }

    public WebKey Key { get; } = WebKey.Create();

    public int Port { get; private set; }

    public string Link => WebLinks.To("localhost", Port, Key);

    public static Lesson Lesson(string bars, int tempo = 60, string id = "t") =>
        Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Урок {id}\nid: {id}\ntempo: {tempo}\ntime: 4/4\n{bars}", id).Value).Lesson;

    /// <param name="port">Прежний порт, если программу запускают снова.</param>
    public async Task<WebStand> StartAsync(int port = 0, Action<ILoggingBuilder>? log = null)
    {
        _app = WebServer.Build(
            new WebServices(Clock, Inputs, Clicks, new StubModule("NUX DM-310 MIDI-OUT"), Store, Lessons, History, TimeProvider.System),
            Key, port, isLocal: true, log);
        await _app.StartAsync();
        Port = new Uri(_app.Urls.Single()).Port;
        return this;
    }

    public async Task StopAsync()
    {
        if (_app is { } app)
        {
            _app = null;
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
