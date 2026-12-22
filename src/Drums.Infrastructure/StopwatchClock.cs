using System.Diagnostics;
using Drums.App;

namespace Drums.Infrastructure;

public sealed class StopwatchClock : IClock
{
    private readonly long _start = Stopwatch.GetTimestamp();

    public TimeSpan Now => Stopwatch.GetElapsedTime(_start);
}
