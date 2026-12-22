using System.Collections.Immutable;
using Drums.App;

namespace Drums.TestKit;

/// <summary>Выход, который помнит всё, что должно прозвучать.</summary>
public sealed class RecordingClickOutput(IClock clock) : IClickOutput
{
    private readonly Lock _gate = new();
    private ImmutableList<TimedClick> _clicks = [];

    public ImmutableList<TimedClick> Clicks
    {
        get
        {
            lock (_gate)
            {
                return _clicks;
            }
        }
    }

    public bool IsClosed { get; private set; }

    public string? Problem { get; set; }

    public void Schedule(TimedClick click)
    {
        lock (_gate)
        {
            _clicks = _clicks.Add(click);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _clicks = _clicks.RemoveAll(click => click.At > clock.Now);
        }
    }

    public void Dispose() => IsClosed = true;
}
