using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;
using Microsoft.Playwright;
using static Drums.BrowserTests.PageSteps;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

public sealed class ScorePlacingTests(Browser browser)
{
    private const string Beat = PageSteps.Beat;
    private readonly StopwatchClock _clock = new();

    [Theory]
    [MemberData(nameof(PageSteps.Sizes), MemberType = typeof(PageSteps))]
    public async Task Next_bar_is_seen_before_it_starts(int width, int height)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("grid: 16\n[1-6]\nHH | xxxx xxxx xxxx xxxx |\nSD | ---- x--- ---- x--- |", tempo: 240)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, new() { Width = width, Height = height });
        await OpenLessonAsync(page);
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > innerWidth"));

        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToContainTextAsync("такт 1");
        for (var bar = 1; bar < 6; bar++)
        {
            await Expect(page.Locator("#stage")).ToHaveTextAsync($"такт {bar} из 6", new() { Timeout = 3000 });
            await page.WaitForTimeoutAsync(300);
            Assert.True(await IsSeenAsync(page, bar), $"такт {bar}");
            Assert.True(await IsSeenAsync(page, bar + 1), $"такт {bar + 1} во время {bar}");
        }
    }

    [Theory]
    [MemberData(nameof(PageSteps.Sizes), MemberType = typeof(PageSteps))]
    public async Task Looped_lesson_shows_its_beginning_after_the_last_bar(int width, int height)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("grid: 16\n[1-5]\nHH | xxxx xxxx xxxx xxxx |\nSD | ---- x--- ---- x--- |", tempo: 240)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, new() { Width = width, Height = height });
        await OpenLessonAsync(page);
        await page.Locator("#loop").TapAsync();
        await Expect(page.Locator("#loop")).ToHaveAttributeAsync("aria-pressed", "true");
        await MainButton(page).TapAsync();

        await Expect(page.Locator("#stage")).ToHaveTextAsync("проход 1, такт 5", new() { Timeout = 10000 });
        await page.WaitForTimeoutAsync(300);
        Assert.True(await IsSeenAsync(page, 5));
        Assert.True(await IsSeenAsync(page, 1) || await IsSeenAsync(page, 1, "data-next"));

        await Expect(page.Locator("#stage")).ToHaveTextAsync("проход 2, такт 1");
        Assert.True(await IsSeenAsync(page, 1));
        await CallMenuAsync(page);
        await page.Locator("#stop").TapAsync();
        await page.Locator("#notes").TapAsync();
        await page.Locator("#loop").TapAsync();
        await Expect(page.Locator("#loop")).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(page.Locator("[data-next]")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Turning_the_device_keeps_the_lesson_going()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat.Replace("[1-2]", "[1-8]"), tempo: 120)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await OpenLessonAsync(page);
        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToContainTextAsync("такт 1");
        await page.SetViewportSizeAsync(Browser.PhoneAside.Width, Browser.PhoneAside.Height);

        await Expect(MainButton(page)).ToHaveTextAsync("Пауза");
        await Expect(page.Locator(".head")).ToHaveCountAsync(64);

        // Поворот обрабатывается не сразу, а такт за это время может смениться.
        await page.WaitForFunctionAsync("() => document.querySelector('#score svg').getBoundingClientRect().height <= document.getElementById('score').clientHeight");
        await page.WaitForTimeoutAsync(300);
        var bar = await page.EvaluateAsync<int>("() => Number(document.getElementById('stage').textContent.match(/такт (\\d+)/)[1])");
        Assert.True(await IsSeenAsync(page, bar) && await IsSeenAsync(page, bar + 1), $"такты {bar} и {bar + 1}");
        Assert.False(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > innerWidth"));
        Assert.Single(stand.Inputs.Connected);
    }
}
