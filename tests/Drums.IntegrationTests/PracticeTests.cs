using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;

namespace Drums.IntegrationTests;

public sealed class PracticeTests
{
    private readonly StopwatchClock _clock = new();

    /// <summary>Виртуальный игрок бьёт по нотам в срок, удары идут через настоящий MIDI-драйвер.</summary>
    [Fact]
    public async Task Урок_сыгранный_вовремя_засчитан_целиком()
    {
        var latency = TimeSpan.FromMilliseconds(40);
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse(
            "title: Т\ntempo: 240\ntime: 4/4\ngrid: 8\n[1-2]\nHH | x-x- x-x- |\nSD | --x- --x- |\nBD | x--- x--- |", "t").Value).Lesson;
        var pads = new Dictionary<Drum, int> { [Drum.HiHat] = 42, [Drum.Snare] = 38, [Drum.Kick] = 36 };
        var kit = DrumKit.Empty.Assign(new(Drum.HiHat, Opening: Opening.Closed), [42]).Assign(new(Drum.Snare), [38]).Assign(new(Drum.Kick), [36]);

        using var device = new VirtualDrumKit();
        var inputs = new MidiDrumInputs(_clock);
        using var input = Assert.IsType<Connected>(inputs.Connect(inputs.List().Single(port => port.Name == device.Name).Id).Value).Input;
        var output = new EchoTracker(new RecordingClickOutput(_clock), new AudioClick("тест"));
        var session = new PracticeSession(_clock, input, output, lesson, new PracticeOptions(
            240, HitWindows.Of(HitLevel.Beginner), MetronomeSettings.Default, latency, kit, FilterSettings.Default));
        var running = session.RunAsync(TestContext.Current.CancellationToken);

        foreach (var note in session.Snapshot.Score.Notes)
        {
            while (_clock.Now < note.At + latency)
            {
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }

            device.Strike(pads[note.Note.Pad.Drum]);
        }

        await running.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var end = session.Snapshot;
        Assert.Equal(new Finished(Complete: true), end.Stage.Value);
        Assert.Equal(100, ScoreSummary.Of(end.Score).SuccessPercent);
        Assert.InRange(ScoreSummary.Of(end.Score).MeanDelta.TotalMilliseconds, -2, 15);
    }

    /// <summary>Брейк по напольному и сразу начало: один переход сыгран без паузы, перед другим игрок задумался.</summary>
    [Fact]
    public async Task Переход_из_конца_брейка_к_началу_попадает_в_итог()
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse(
            "title: Т\ntempo: 120\ntime: 2/4\ngrid: 16\n[1]\nSD | x--- ---- |\nFT | ---- xxxx |", "t").Value).Lesson;
        var kit = DrumKit.Empty.Assign(new(Drum.Snare), [38]).Assign(new(Drum.FloorTom), [43]);

        using var device = new VirtualDrumKit();
        var inputs = new MidiDrumInputs(_clock);
        using var input = Assert.IsType<Connected>(inputs.Connect(inputs.List().Single(port => port.Name == device.Name).Id).Value).Input;
        var session = new PracticeSession(_clock, input, new EchoTracker(new RecordingClickOutput(_clock), new AudioClick("тест")), lesson, new PracticeOptions(
            120, HitWindows.Of(HitLevel.Beginner), MetronomeSettings.Default, TimeSpan.Zero, kit, FilterSettings.Default)
        {
            Mode = new LoopedBars(FirstBar: 0, EndBar: 1, Passes: 3, Ramp: null),
        });
        var start = session.Snapshot.Score.Notes[0].At;
        var running = session.RunAsync(TestContext.Current.CancellationToken);

        for (var pass = 0; pass < 3; pass++)
        {
            foreach (var (note, at) in ((int, double)[])[(38, pass == 2 ? 60 : 0), (43, 500), (43, 625), (43, 750), (43, 875)])
            {
                while (_clock.Now < start + TimeSpan.FromMilliseconds((pass * 1000) + at))
                {
                    await Task.Delay(1, TestContext.Current.CancellationToken);
                }

                device.Strike(note);
            }
        }

        await running.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        var end = session.Snapshot;
        Assert.Equal(new Finished(Complete: true), end.Stage.Value);
        Assert.Equal([100, 100, 100], end.Passes.Select(pass => pass.Summary.SuccessPercent));
        var seam = SeamSummary.Of(end.Passes);
        Assert.Equal((2, 1), (seam.Total, seam.Clean));
        Assert.InRange(seam.MeanGap!.Value.TotalMilliseconds, 20, 40);
    }
}
