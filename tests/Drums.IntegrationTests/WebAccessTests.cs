using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Drums.App;
using Drums.TestKit;
using Drums.Web;
using Microsoft.Extensions.Logging;

namespace Drums.IntegrationTests;

public sealed class WebAccessTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("drums-web-").FullName;
    private readonly ManualClock _clock = new();

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public async Task Page_is_served_from_the_program_itself()
    {
        await using var stand = await new WebStand(_clock).StartAsync();
        using var http = new HttpClient();

        using var page = await http.GetAsync(stand.Link, TestContext.Current.CancellationToken);
        var text = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("no-cache", $"{page.Headers.CacheControl}");
        Assert.DoesNotContain("{{version}}", text);
        using var missing = await http.GetAsync($"http://localhost:{stand.Port}/web.json", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef")]
    public async Task Wrong_key_gets_no_lessons(string key)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("[1]\nSD | x--- ---- ---- ---- |")).StartAsync();
        using var page = await WebPage.OpenAsync(stand, key);
        await page.ClosedAsync();

        Assert.Equal(WebServer.WrongKey, page.CloseCode);
        Assert.False(page.Has("lessons"));
    }

    [Fact]
    public async Task Another_site_is_refused_even_with_the_key()
    {
        await using var stand = await new WebStand(_clock).StartAsync();

        await Assert.ThrowsAsync<WebSocketException>(() => WebPage.OpenAsync(stand, origin: "http://evil.example"));
        using var own = await WebPage.OpenAsync(stand, origin: $"http://localhost:{stand.Port}");
        await own.WaitAsync(() => own.Has("lessons"), "уроки");
    }

    [Fact]
    public async Task Key_does_not_get_into_the_log()
    {
        var log = new MemoryLog();
        await using var stand = await new WebStand(_clock).StartAsync(log: logging => logging.AddProvider(log));
        using var http = new HttpClient();
        await http.GetStringAsync(stand.Link, TestContext.Current.CancellationToken);
        using var refused = await WebPage.OpenAsync(stand, "wrong");
        using var page = await WebPage.OpenAsync(stand);
        await page.WaitAsync(() => page.Has("lessons"), "уроки");

        Assert.DoesNotContain(log.Lines, line => line.Contains(stand.Key.Value));
    }

    [Fact]
    public void Key_survives_restarts_until_it_is_renewed()
    {
        var first = WebKey.LoadOrCreate(_home, renew: false);

        Assert.Equal(first, WebKey.LoadOrCreate(_home, renew: false));
        var second = WebKey.LoadOrCreate(_home, renew: true);
        Assert.False(second.Matches(first.Value));
        Assert.Equal(second, WebKey.LoadOrCreate(_home, renew: false));
    }

    [Theory]
    [InlineData("не json")]
    [InlineData("{}")]
    [InlineData("{\"key\":\"\"}")]
    public void Broken_key_file_is_replaced(string text)
    {
        File.WriteAllText(Path.Combine(_home, "web.json"), text);
        var key = WebKey.LoadOrCreate(_home, renew: false);

        Assert.False(key.Matches(""));
        Assert.Equal(key, WebKey.LoadOrCreate(_home, renew: false));
    }

    [Fact]
    public void Arguments_choose_port_and_mode()
    {
        Assert.Equal(new WebOptions(5080), WebArguments.Parse([]).Value);
        Assert.Equal(new WebOptions(6000, IsLocal: true, NewKey: true), WebArguments.Parse(["--port", "6000", "--local", "--new-key"]).Value);
        Assert.Equal(new WebHelp(null), WebArguments.Parse(["--help"]).Value);
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("--port", "0")]
    [InlineData("--port", "много")]
    [InlineData("--prot", "6000")]
    public void Wrong_arguments_are_explained(params string[] args) =>
        Assert.NotNull(Assert.IsType<WebHelp>(WebArguments.Parse(args).Value).Problem);

    [Fact]
    public async Task Busy_port_fails_to_start()
    {
        using var busy = new TcpListener(IPAddress.Loopback, 0);
        busy.Start();
        await using var stand = new WebStand(_clock);

        await Assert.ThrowsAsync<IOException>(() => stand.StartAsync(((IPEndPoint)busy.LocalEndpoint).Port));
    }

    [Fact]
    public void Greeting_shows_links_that_other_devices_can_open()
    {
        var key = new WebKey("k");
        var home = WebLinks.Greeting(new WebOptions(), 5080, key, IPAddress.Parse("192.168.1.7"), "mac.local");
        Assert.Contains("http://192.168.1.7:5080/?key=k", home);
        Assert.Contains("http://mac.local:5080/?key=k", home);
        Assert.Contains("█", home);

        var local = WebLinks.Greeting(new WebOptions(IsLocal: true), 5080, key, IPAddress.Parse("192.168.1.7"), "mac.local");
        Assert.Contains("http://localhost:5080/?key=k", local);
        Assert.DoesNotContain("192.168", local);
        Assert.Contains("Сеть не найдена", WebLinks.Greeting(new WebOptions(), 5080, key, null, null));
    }

    private sealed class MemoryLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
