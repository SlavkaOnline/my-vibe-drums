using Drums.App;
using Drums.Core;
using Drums.Infrastructure;

namespace Drums.IntegrationTests;

public sealed class ClickOutputTests
{
    private static readonly ClickTrack Track = new(new TimeSignature(4, 4), ClickDivision.Quarters, Accent: true);
    private readonly StopwatchClock _clock = new();

    [Fact]
    public async Task Клик_через_модуль_ровный_и_не_считается_ударом()
    {
        using var kit = new VirtualDrumKit();
        using var input = Assert.IsType<Connected>(new MidiDrumInputs(_clock).Connect(
            new MidiDrumInputs(_clock).List().Single(port => port.Name == kit.Name).Id).Value).Input;
        var note = new ModuleNote(10, 76, 110);
        var port = new MidiModuleSound().List().Single(port => port.Name == kit.Name);
        using var output = Assert.IsType<ClickReady>(new ClickOutputs(_clock).Open(new ModuleClick(port.Id, note)).Value).Output;
        var metronome = new Metronome(_clock, output);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        metronome.Start(Track, tempo: 240, volume: 100);
        var running = metronome.RunAsync(stop.Token);
        var clicks = new List<NoteStruck>();
        while (clicks.Count < 9)
        {
            clicks.Add(Assert.IsType<NoteStruck>((await input.Signals.ReadAsync(TestContext.Current.CancellationToken)).Value));
        }

        stop.Cancel();
        await running;
        metronome.Stop();

        var expected = clicks.Select((_, index) => clicks[0].At + TimeSpan.FromMilliseconds(250 * index)).ToList();
        Assert.All(clicks.Zip(expected), pair => Assert.InRange((pair.First.At - pair.Second).TotalMilliseconds, -5, 5));
        Assert.Equal([127, 89, 89, 89, 127, 89, 89, 89, 127], clicks.Select(click => click.Velocity));

        var echo = expected.Aggregate(ClickEcho.For(note), (all, at) => all.Add(at));
        foreach (var click in clicks)
        {
            (echo, var isEcho) = echo.Check(click);
            Assert.True(isEcho);
        }
    }

    [Fact]
    public void Беззвучный_клик_открывает_настоящий_звуковой_выход()
    {
        var outputs = new ClickOutputs(_clock);
        var name = outputs.AudioOutputs().FirstOrDefault(output => output.IsDefault)?.Name;
        Assert.SkipWhen(name is null, "На этом компьютере нет звукового выхода");

        using var output = Assert.IsType<ClickReady>(outputs.Open(new AudioClick(name)).Value).Output;
        output.Schedule(new TimedClick(_clock.Now, ClickKind.Accent, Volume: 0));

        Assert.Null(output.Problem);
    }

    [Fact]
    public void Отсутствующий_выход_объясняется()
    {
        var opening = new ClickOutputs(_clock).Open(new AudioClick("нет такого"));

        Assert.Contains("нет такого", Assert.IsType<ClickUnavailable>(opening.Value).Reason);
    }

    /// <summary>Десять минут звука считаются без звуковой карты: её часы спешат, а буферы приходят неровно.</summary>
    [Fact]
    public void За_десять_минут_звук_клика_не_уходит_от_расчётного()
    {
        const int rate = 48000;
        const int frames = 240;
        const double cardSpeed = 1.0002;
        var mixer = new ClickMixer(rate);
        var random = new Random(310);
        var buffer = new float[frames * 2];
        var first = 1.0;
        var clicks = Track.Between(0, 1200 * Lesson.TicksPerQuarter).Select(click => first + (click.Tick / 24.0)).ToList();
        clicks.ForEach(at => mixer.Schedule(new TimedClick(TimeSpan.FromSeconds(at), ClickKind.Beat, 100)));

        var heard = new List<double>();
        var quiet = rate;
        for (long rendered = 0; rendered < 602L * rate; rendered += frames)
        {
            var start = rendered / (rate * cardSpeed);
            mixer.Render(buffer, 2, TimeSpan.FromSeconds(start + (random.NextDouble() * 0.002)));
            for (var frame = 0; frame < frames; frame++)
            {
                if (buffer[frame * 2] == 0)
                {
                    quiet++;
                    continue;
                }

                if (quiet > rate / 10)
                {
                    heard.Add(start + (frame / (rate * cardSpeed)));
                }

                quiet = 0;
            }
        }

        Assert.Equal(clicks.Count, heard.Count);
        Assert.All(heard.Zip(clicks), pair => Assert.InRange((pair.First - pair.Second) * 1000, -5, 5));
    }
}
