namespace Drums.App;

/// <summary>Читает сигналы установки и публикует снимки. Интерфейс берёт <see cref="State"/>, когда ему удобно.</summary>
public sealed class LiveMonitor(IDrumInput input)
{
    private volatile MonitorState _state = MonitorState.Empty;

    public MonitorState State => _state;

    /// <summary>Работает, пока соединение открыто.</summary>
    public async Task RunAsync(CancellationToken cancellation = default)
    {
        await foreach (var signal in input.Signals.ReadAllAsync(cancellation))
        {
            _state = _state.Apply(signal);
        }
    }
}
