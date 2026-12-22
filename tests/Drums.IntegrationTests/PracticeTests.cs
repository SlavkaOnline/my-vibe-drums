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
}
