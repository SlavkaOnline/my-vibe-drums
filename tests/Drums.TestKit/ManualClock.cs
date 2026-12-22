using Drums.App;

namespace Drums.TestKit;

/// <summary>Часы, которые идут только по команде теста.</summary>
public sealed class ManualClock : IClock
{
    public TimeSpan Now { get; private set; }

    public void Advance(TimeSpan by) => Now += by;
}
