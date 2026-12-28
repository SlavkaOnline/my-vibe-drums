using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Drums.App;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Drums.Web;

/// <summary>Отдаёт страницу и соединяет её с комнатой.</summary>
public static class WebServer
{
    /// <summary>Код закрытия: ключ в ссылке не подошёл.</summary>
    public const int WrongKey = 4401;

    private const int MaxMessage = 4096;
    private static readonly string Version = typeof(WebServer).Module.ModuleVersionId.ToString("N");

    /// <param name="port">0 - любой свободный.</param>
    public static WebApplication Build(WebServices services, WebKey key, int port, bool isLocal, Action<ILoggingBuilder>? log = null)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(isLocal ? IPAddress.Loopback : IPAddress.Any, port);
        });

        // Подробный журнал записал бы адрес запроса вместе с ключом.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        // О занятом порте и поломке комнаты словами говорит Program.
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
        (log ?? (logging => logging.AddSimpleConsole()))(builder.Logging);
        builder.Services.AddRoutingCore();
        builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(10));
        builder.Services.AddSingleton(new PracticeRoom(services));
        builder.Services.AddHostedService(provider => provider.GetRequiredService<PracticeRoom>());

        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(5), KeepAliveTimeout = TimeSpan.FromSeconds(5) });
        app.Map("/live", (HttpContext http, PracticeRoom room, IHostApplicationLifetime life) => ConnectAsync(http, room, key, services.Clock, life.ApplicationStopping));
        app.MapGet("/{file?}", (string? file, HttpContext http) => PageAsync(file ?? "index.html", http));
        return app;
    }

    private static async Task PageAsync(string file, HttpContext http)
    {
        await using var content = typeof(WebServer).Assembly.GetManifestResourceStream($"page/{file}");
        if (content is null)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        http.Response.ContentType = Path.GetExtension(file) switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream",
        };
        http.Response.Headers.CacheControl = "no-cache";

        // Ключ стоит в адресе страницы и не должен уйти дальше.
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (file == "index.html")
        {
            using var reader = new StreamReader(content);
            await http.Response.WriteAsync((await reader.ReadToEndAsync()).Replace("{{version}}", Version, StringComparison.Ordinal));
            return;
        }

        await content.CopyToAsync(http.Response.Body);
    }

    private static async Task ConnectAsync(HttpContext http, PracticeRoom room, WebKey key, IClock clock, CancellationToken stopping)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Браузер всегда называет сайт, с которого открыто соединение.
        if (http.Request.Headers.Origin is [{ } origin] && !(Uri.TryCreate(origin, UriKind.Absolute, out var site) && site.Authority == http.Request.Host.Value))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        using var socket = await http.WebSockets.AcceptWebSocketAsync();
        if (!key.Matches(http.Request.Query["key"]))
        {
            // Соединение сначала принимается: причину отказа до него страница узнать не может.
            await CloseAsync(socket, (WebSocketCloseStatus)WrongKey);
            return;
        }

        var client = new WebClient();
        client.Put(Slot.Hello, Wire.Pack(new HelloMessage(Version)));
        room.Join(client);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, stopping);
        try
        {
            var talk = (Task[])[SendAsync(socket, client, over.Token), ReceiveAsync(socket, room, client, clock, over.Token)];
            await Task.WhenAny(talk);
            await over.CancelAsync();
            await Task.WhenAll(talk);
        }
        finally
        {
            room.Leave(client);
        }

        if (socket.State is WebSocketState.CloseReceived)
        {
            await CloseAsync(socket, WebSocketCloseStatus.NormalClosure);
        }
    }

    private static async Task SendAsync(WebSocket socket, WebClient client, CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                foreach (var message in await client.TakeAsync(cancellation))
                {
                    await socket.SendAsync(message, WebSocketMessageType.Text, endOfMessage: true, cancellation);
                }
            }
        }
        catch (Exception end) when (end is OperationCanceledException or WebSocketException)
        {
        }
    }

    private static async Task ReceiveAsync(WebSocket socket, PracticeRoom room, WebClient client, IClock clock, CancellationToken cancellation)
    {
        var buffer = new byte[MaxMessage];
        try
        {
            while (true)
            {
                var received = await socket.ReceiveAsync(buffer, cancellation);
                if (received.MessageType is not WebSocketMessageType.Text || !received.EndOfMessage)
                {
                    return;
                }

                Hear(buffer.AsMemory(0, received.Count), room, client, clock);
            }
        }
        catch (Exception end) when (end is OperationCanceledException or WebSocketException)
        {
        }
    }

    private static void Hear(ReadOnlyMemory<byte> text, PracticeRoom room, WebClient client, IClock clock)
    {
        var at = clock.Now;
        try
        {
            using var message = JsonDocument.Parse(text);
            if (WebCommand.Text(message.RootElement, "kind") == "ping")
            {
                if (message.RootElement.TryGetProperty("at", out var sent) && sent.ValueKind is JsonValueKind.Number)
                {
                    client.Put(Slot.Pong, Wire.Pack(new PongMessage(sent.GetDouble(), at.TotalMilliseconds)));
                }
            }
            else if (WebCommand.Parse(message.RootElement) is { } command)
            {
                room.Send(command);
            }
        }
        catch (JsonException)
        {
            // Чужое сообщение не должно обрывать урок.
        }
    }

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await socket.CloseOutputAsync(status, null, patience.Token);
        }
        catch (Exception end) when (end is OperationCanceledException or WebSocketException)
        {
        }
    }
}
