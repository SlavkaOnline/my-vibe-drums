using Drums.Core;

namespace Drums.App;

/// <summary>Метроном, который играет сам, пока его не закроют. Закрывает и выход.</summary>
public sealed class RunningMetronome : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _running;

    public RunningMetronome(IClock clock, IClickOutput output, ClickTrack track, int tempo, int volume)
    {
        Output = output;
        Metronome = new Metronome(clock, output);
        Metronome.Start(track, tempo, volume);
        _running = Task.Run(() => Metronome.RunAsync(_stop.Token));
    }

    public IClickOutput Output { get; }

    public Metronome Metronome { get; }

    public void Dispose()
    {
        _stop.Cancel();
        _running.Wait();
        Metronome.Stop();
        Output.Dispose();
        _stop.Dispose();
    }
}
