using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace Drums.IntegrationTests;

/// <summary>Страница без браузера: помнит последнее сообщение каждого вида.</summary>
internal sealed class WebPage : IDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<string, JsonElement> _last = new();
    private Task _listening = Task.CompletedTask;

    public int? CloseCode => (int?)_socket.CloseStatus;

    public JsonElement State => _last["state"];

    public JsonElement this[string kind] => _last[kind];

    public static async Task<WebPage> OpenAsync(WebStand stand, string? key = null, string? origin = null, bool listens = true)
    {
        var page = new WebPage();
        if (origin is not null)
        {
            page._socket.Options.SetRequestHeader("Origin", origin);
        }

        await page._socket.ConnectAsync(new Uri($"ws://localhost:{stand.Port}/live?key={key ?? stand.Key.Value}"), TestContext.Current.CancellationToken);
        page._listening = listens ? page.ListenAsync() : Task.CompletedTask;
        return page;
    }

    public Task SendAsync(object message) =>
        _socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, TestContext.Current.CancellationToken);

    public Task SendAsync(string kind) => SendAsync(new { kind });

    public bool Has(string kind) => _last.ContainsKey(kind);

    public bool Is(string stage) => _last.TryGetValue("state", out var state) && state.GetProperty("stage").GetString() == stage;

    public Task WaitStageAsync(string stage) => WaitAsync(() => Is(stage), $"стадия {stage}");

    public async Task WaitAsync(Func<bool> condition, string what)
    {
        for (var left = 500; !condition(); left--)
        {
            Assert.True(left > 0, $"Не дождались: {what}. Состояние: {(_last.TryGetValue("state", out var state) ? state : "нет")}");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Ждёт, пока сервер закроет соединение.</summary>
    public Task ClosedAsync() => _listening.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    public void Dispose() => _socket.Dispose();

    private async Task ListenAsync()
    {
        var buffer = new byte[1 << 20];
        try
        {
            while (true)
            {
                var used = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    part = await _socket.ReceiveAsync(buffer.AsMemory(used), CancellationToken.None);
                    used += part.Count;
                }
                while (!part.EndOfMessage);

                if (part.MessageType is WebSocketMessageType.Close)
                {
                    return;
                }

                var message = JsonDocument.Parse(buffer.AsMemory(0, used).ToArray()).RootElement;
                _last[message.GetProperty("kind").GetString()!] = message;
            }
        }
        catch (Exception end) when (end is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }
}
