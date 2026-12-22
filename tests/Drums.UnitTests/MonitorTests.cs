using Drums.App;
using Drums.TestKit;

namespace Drums.UnitTests;

public sealed class MonitorTests
{
    private readonly ManualClock _clock = new();

    [Fact]
    public async Task Помнит_только_последние_сигналы_но_считает_все_удары()
    {
        var state = await Play(kit =>
        {
            for (var i = 0; i < MonitorState.RecentLimit + 5; i++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                kit.Strike(38);
            }
        });

        Assert.Equal(MonitorState.RecentLimit, state.Recent.Count);
        Assert.Equal(TimeSpan.FromSeconds(6), state.Recent[0].At);
        Assert.Equal(MonitorState.RecentLimit + 5, Assert.Single(state.Notes.Values).Hits);
    }

    [Fact]
    public async Task Педаль_показывает_диапазон_и_текущее_положение()
    {
        var state = await Play(kit =>
        {
            kit.MovePedal(50);
            kit.MovePedal(127);
            kit.MovePedal(0);
            kit.MovePedal(64);
        });

        Assert.Equal([new ControlSummary(10, 4, 0, 127, 64)], state.Controls.Values);
    }

    [Fact]
    public async Task Отключение_сохраняет_собранное()
    {
        var state = await Play(kit =>
        {
            kit.Strike(36);
            kit.Unplug();
        });

        Assert.False(state.IsConnected);
        Assert.Single(state.Notes);
    }

    private async Task<MonitorState> Play(Action<ScriptedDrumInput> play)
    {
        using var kit = new ScriptedDrumInput(_clock);
        var monitor = new LiveMonitor(kit);
        play(kit);
        kit.Dispose();
        await monitor.RunAsync(TestContext.Current.CancellationToken);
        return monitor.State;
    }
}
