using System.Text.Json;
using Drums.TestKit;

namespace Drums.BrowserTests;

/// <summary>Расчёт ползунка проверяется в самом браузере, но со своим временем.</summary>
public sealed class PositionTests(Browser browser)
{
    // Сервер на 5000 мс впереди страницы, темп 60 - это 12 делений в секунду.
    private const string Setup = """
        const { Cursor, ServerClock } = await import('/position.js');
        const clock = new ServerClock();
        clock.answer(0, 20, 5010);
        const cursor = new Cursor(clock);
        const range = (from, to, repeats) => cursor.setRange({ from, to, repeats });
        const say = (now, tick, more = {}) => cursor.update({ tick, startTick: 0, tempo: 60, moves: true, at: now + 5000, ...more }, now);
        const walk = (from, to) => { const seen = []; for (let now = from; now <= to; now += 16) seen.push(cursor.at(now)); return seen; };
        range(0, 480, false);
        """;

    [Fact]
    public async Task Gaps_up_to_250_ms_do_not_stop_or_pull_back_the_cursor()
    {
        var seen = await RunAsync("""
            say(0, 0);
            const seen = [];
            for (const [from, to] of [[0, 50], [50, 300], [300, 350], [350, 600]]) {
              say(from, from * 0.012);
              seen.push(...walk(from, to - 1));
            }
            return seen;
            """);

        Assert.All(seen.Zip(seen.Skip(1)), step => Assert.InRange(step.Second - step.First, 0.02, 0.35));
        Assert.Equal(599 * 0.012, seen[^1], tolerance: 0.36);
    }

    [Fact]
    public async Task Fast_answer_sets_the_clock_and_slow_ones_do_not_spoil_it()
    {
        var seen = await RunAsync("""
            clock.answer(100, 500, 5110);
            say(1000, 12);
            return [cursor.at(1000), cursor.at(1100)];
            """);

        Assert.Equal([12, 13.2], seen.Select(tick => Math.Round(tick, 6)));
    }

    [Fact]
    public async Task New_tempo_goes_on_from_the_same_place()
    {
        var seen = await RunAsync("""
            say(0, 0);
            const seen = walk(0, 1000);
            say(1000, 12, { tempo: 120 });
            return [...seen, ...walk(1008, 2000)];
            """);

        Assert.All(seen.Zip(seen.Skip(1)), step => Assert.InRange(step.Second - step.First, 0.05, 0.5));
        Assert.InRange(seen[^1], 35, 36.1);
    }

    [Fact]
    public async Task Next_pass_starts_from_the_first_repeated_bar()
    {
        var seen = await RunAsync("""
            range(48, 96, true);
            say(0, 95);
            const seen = walk(0, 200);
            say(200, 49.4);
            return [...seen, cursor.at(216)];
            """);

        Assert.InRange(seen[0], 95, 96);
        Assert.InRange(seen[^1], 49.4, 49.8);
        Assert.DoesNotContain(seen, tick => tick is < 48 or >= 96);
    }

    [Fact]
    public async Task Pause_is_shown_at_once()
    {
        var seen = await RunAsync("""
            say(0, 0);
            walk(0, 500);
            say(500, 0, { moves: false });
            return [cursor.at(501), cursor.at(900)];
            """);

        Assert.Equal([0, 0], seen);
    }

    [Fact]
    public async Task Silence_longer_than_a_second_stops_the_cursor()
    {
        var seen = await RunAsync("""
            say(0, 0);
            walk(0, 1000);
            return [cursor.at(1010), cursor.at(3000), cursor.isLost(990) ? 1 : 0, cursor.isLost(1010) ? 1 : 0];
            """);

        Assert.Equal(seen[0], seen[1]);
        Assert.Equal([0, 1], seen[2..]);
    }

    private async Task<double[]> RunAsync(string script)
    {
        await using var stand = await new WebStand(new ManualClock()).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Pad);
        var seen = await page.EvaluateAsync<JsonElement>($"async () => {{ {Setup} {script} }}");
        await page.Context.CloseAsync();
        return [.. seen.EnumerateArray().Select(value => value.GetDouble())];
    }
}
