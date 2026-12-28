using System.Text.RegularExpressions;
using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;
using Microsoft.Playwright;
using static Drums.BrowserTests.PageSteps;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

public sealed class OutcomeTests(Browser browser)
{
    private readonly StopwatchClock _clock = new();

    [Fact]
    public async Task Hits_are_marked_with_a_sign_and_explained_and_the_outcome_follows()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("grid: 8\n[1-2]\nSD | x-x- x-x- |", tempo: 120)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Pad);
        await OpenLessonAsync(page);
        await MainButton(page).TapAsync();
        await Expect(page.Locator("#count")).ToBeVisibleAsync();

        // Четыре клика отсчёта, пятый звучит на первой доле урока.
        await page.WaitForConditionAsync(() => stand.Clicks.Opened[^1].Output.Clicks.Count > 4);
        var start = stand.Clicks.Opened[^1].Output.Clicks[4].At;

        await StrikeAsync(500, WebStand.Snare);
        await StrikeAsync(1000 - 55, WebStand.Snare);
        await StrikeAsync(1500 + 55, WebStand.Snare);
        await StrikeAsync(2000, WebStand.Kick);
        await StrikeAsync(2750, WebStand.Snare);

        await Expect(Head(page, 1)).ToHaveClassAsync("head perfect");
        await Expect(Head(page, 2)).ToHaveClassAsync("head early");
        await Expect(Head(page, 3)).ToHaveClassAsync("head late");
        await Expect(Head(page, 4)).ToHaveClassAsync("head wrong");
        await Expect(page.Locator(".extra")).ToHaveCountAsync(1);
        Assert.Equal(["✗", "✓", "‹", "›", "✗"], await page.Locator(".head .sign").EvaluateAllAsync<string[]>("all => all.slice(0, 5).map(sign => sign.textContent)"));
        await Expect(page.Locator("#note")).ToContainTextAsync(new Regex("Лишний удар|Пропуск|Не тот барабан"));

        await Expect(page.Locator("#outcome")).ToBeVisibleAsync();
        await Expect(page.Locator("#success")).ToHaveTextAsync("33%");
        await Expect(page.Locator("#outcome-bars li")).ToHaveCountAsync(2);
        await Expect(page.Locator("#repeat")).ToHaveTextAsync("Повторить такт 2");

        await page.Locator("#repeat").TapAsync();
        await Expect(page.Locator("#stage")).ToContainTextAsync("проход 1");
        await Expect(page.Locator(".bar")).ToHaveCountAsync(1);
        await CallMenuAsync(page);
        await page.Locator("#stop").TapAsync();
        await page.Locator("#whole").TapAsync();
        await Expect(page.Locator(".bar")).ToHaveCountAsync(2);
        await Expect(page.Locator("#whole")).ToBeHiddenAsync();

        async Task StrikeAsync(int ms, int note)
        {
            while (_clock.Now < start + TimeSpan.FromMilliseconds(ms))
            {
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }

            stand.Inputs.Connected[^1].Strike(note);
        }
    }

    [Fact]
    public async Task Play_again_unsaved_result_and_empty_run()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson("[1]\nSD | x--- ---- ---- ---- |", tempo: 240)).StartAsync();
        stand.History.Broken = "диск полон";
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await OpenLessonAsync(page);

        await MainButton(page).TapAsync();
        await CallMenuAsync(page);
        await page.Locator("#stop").TapAsync();
        await Expect(MainButton(page)).ToHaveTextAsync("Ещё раз");
        await Expect(page.Locator("#outcome")).ToBeHiddenAsync();
        await Expect(page.Locator("#percent")).ToBeEmptyAsync();

        await MainButton(page).TapAsync();
        await Expect(page.Locator("#history-problem")).ToHaveTextAsync("Не сохранено: диск полон");
        await MainButton(page).TapAsync();
        await Expect(page.Locator("#outcome")).ToBeHiddenAsync();
        await Expect(page.Locator("#outcome")).ToBeVisibleAsync();
        await page.Locator("#notes").TapAsync();
        await Expect(page.Locator("#outcome")).ToBeHiddenAsync();
    }
}
