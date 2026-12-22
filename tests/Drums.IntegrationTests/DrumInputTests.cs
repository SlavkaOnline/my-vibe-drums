using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;

namespace Drums.IntegrationTests;

public sealed class DrumInputTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly StopwatchClock _clock = new();

    [Fact]
    public void Connected_kit_is_listed()
    {
        using var kit = new VirtualDrumKit();

        Assert.Contains(new MidiDrumInputs(_clock).List(), port => port.Name == kit.Name);
    }

    [Fact]
    public void Unknown_device_is_not_found()
    {
        var connection = new MidiDrumInputs(_clock).Connect("нет такого");

        Assert.Equal(new PortNotFound("нет такого"), connection.Value);
    }

    [Fact]
    public async Task Hits_and_pedal_arrive_in_order()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);

        kit.Strike(38, 90);
        kit.MovePedal(64);
        kit.Strike(36, 120);

        Assert.Collection(
            await Take(input, 3),
            signal => Assert.Equivalent(new { Channel = 10, Note = 38, Velocity = 90 }, signal.Value),
            signal => Assert.Equivalent(new { Channel = 10, Controller = 4, Value = 64 }, signal.Value),
            signal => Assert.Equivalent(new { Channel = 10, Note = 36, Velocity = 120 }, signal.Value));
    }

    [Fact]
    public async Task Note_release_is_not_a_hit()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);

        kit.Send(new NoteOnEvent((SevenBitNumber)38, (SevenBitNumber)0));
        kit.Strike(36);

        var first = Assert.Single(await Take(input, 1));
        Assert.Equivalent(new { Note = 36 }, first.Value);
    }

    [Fact]
    public async Task Hit_time_does_not_depend_on_when_it_is_read()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);

        var before = _clock.Now;
        kit.Strike(38);
        var after = _clock.Now;
        await Task.Delay(200, TestContext.Current.CancellationToken);

        var hit = Assert.Single(await Take(input, 1));
        var tolerance = TimeSpan.FromMilliseconds(5);
        Assert.InRange(hit.At, before - tolerance, after + tolerance);
    }

    [Fact]
    public async Task Unplugging_reports_device_loss_and_ends_the_stream()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);

        await kit.UnplugAsync();

        var lost = Assert.Single(await Take(input, 1));
        Assert.IsType<DeviceLost>(lost.Value);
        await input.Signals.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Monitor_summarizes_real_events()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);
        var monitor = new LiveMonitor(input);
        var running = monitor.RunAsync(TestContext.Current.CancellationToken);

        kit.Strike(38, 60);
        kit.Strike(38, 110);
        kit.MovePedal(10);
        kit.MovePedal(90);

        // Недошедшие события пропадают вместе с устройством, поэтому сначала должно дойти последнее.
        Assert.True(SpinWait.SpinUntil(() => monitor.State.Controls.Values.Any(control => control.Last == 90), Patience));
        await kit.UnplugAsync();
        await running.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([new NoteSummary(10, 38, 2, 60, 110)], monitor.State.Notes.Values);
        Assert.Equal([new ControlSummary(10, 4, 10, 90, 90)], monitor.State.Controls.Values);
        Assert.False(monitor.State.IsConnected);
    }

    [Fact]
    public async Task Note_sent_to_module_reaches_it()
    {
        using var kit = new VirtualDrumKit();
        using var input = Connect(kit);
        var sound = new MidiModuleSound();
        var port = sound.List().Single(p => p.Name == kit.Name);

        var result = sound.Play(port.Id, new ModuleNote(10, 76, 100));

        Assert.IsType<NoteSent>(result.Value);
        Assert.Equivalent(new { Channel = 10, Note = 76, Velocity = 100 }, Assert.Single(await Take(input, 1)).Value);
    }

    private IDrumInput Connect(VirtualDrumKit kit)
    {
        var inputs = new MidiDrumInputs(_clock);
        var port = inputs.List().Single(p => p.Name == kit.Name);
        return Assert.IsType<Connected>(inputs.Connect(port.Id).Value).Input;
    }

    private static async Task<List<DrumSignal>> Take(IDrumInput input, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Patience);
        var signals = new List<DrumSignal>();
        while (signals.Count < count)
        {
            signals.Add(await input.Signals.ReadAsync(timeout.Token));
        }

        return signals;
    }
}
