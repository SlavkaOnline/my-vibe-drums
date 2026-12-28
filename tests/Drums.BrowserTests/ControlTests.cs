using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;
using Microsoft.Playwright;
using static Drums.BrowserTests.PageSteps;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

public sealed class ControlTests(Browser browser)
{
    private const string Beat = PageSteps.Beat;
    private readonly StopwatchClock _clock = new();

    [Theory]
    [MemberData(nameof(PageSteps.Sizes), MemberType = typeof(PageSteps))]
    public async Task Buttons_are_big_enough_and_pause_works_by_touch(int width, int height)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, new() { Width = width, Height = height });
        await OpenLessonAsync(page);
        await MainButton(page).TapAsync();
        await CallMenuAsync(page);
        await Expect(MainButton(page)).ToHaveTextAsync("Пауза");
        foreach (var button in await page.Locator("footer button:visible, #menu").AllAsync())
        {
            var box = await button.BoundingBoxAsync();
            Assert.True(box is { Width: >= 56, Height: >= 56 }, $"{await button.TextContentAsync()}: {box?.Width}x{box?.Height}");
            Assert.True(box!.X >= 0 && box.X + box.Width <= width && box.Y + box.Height <= height, $"{await button.TextContentAsync()} за краем экрана");
        }

        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToHaveTextAsync("пауза");
        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToContainTextAsync("отсчёт");
        await CallMenuAsync(page);
        await page.Locator("#stop").TapAsync();
        await Expect(page.Locator("#stop")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Tempo_buttons_add_up_and_the_coming_tempo_is_shown()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await OpenLessonAsync(page);
        await page.EvaluateAsync("() => { for (const by of [5, 5, 1, -5]) document.querySelector(`[data-tempo='${by}']`).click(); }");
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("66");

        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToContainTextAsync("такт 1");
        await CallMenuAsync(page);
        await page.Locator("[data-tempo='5']").TapAsync();
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("66 → 71");
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("71");
    }

    [Theory]
    [MemberData(nameof(PageSteps.Sizes), MemberType = typeof(PageSteps))]
    public async Task Menu_gives_its_place_to_the_notes_while_playing(int width, int height)
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat.Replace("[1-2]", "[1-8]"))).StartAsync();
        var page = await browser.OpenAsync(stand.Link, new() { Width = width, Height = height });
        await OpenLessonAsync(page);
        var menu = page.Locator("#controls");
        await Expect(menu).ToBeVisibleAsync();
        var before = await RoomAsync();

        await MainButton(page).TapAsync();
        await Expect(menu).ToBeHiddenAsync();
        Assert.True(await RoomAsync() >= before + 56, "ноты не получили места");

        await SwipeAsync("#score", -120);
        await Expect(menu).ToBeVisibleAsync();
        await Expect(page.Locator("#stage")).Not.ToHaveTextAsync("пауза");

        // Движение началось на кнопке паузы, но это не нажатие.
        await SwipeAsync("#main", 120);
        await Expect(menu).ToBeHiddenAsync();
        await SwipeAsync("#score", 0, 200);
        await SwipeAsync("#score", -20);
        await page.WaitForTimeoutAsync(200);
        await Expect(menu).ToBeHiddenAsync();
        await Expect(page.Locator("#stage")).Not.ToHaveTextAsync("пауза");

        await CallMenuAsync(page);
        await MainButton(page).TapAsync();
        await Expect(page.Locator("#stage")).ToHaveTextAsync("пауза");
        await Expect(menu).ToBeVisibleAsync();
        await page.Locator("#menu").TapAsync();
        await Expect(menu).ToBeHiddenAsync();
        await page.Locator("#menu").TapAsync();
        await MainButton(page).TapAsync();
        await Expect(menu).ToBeHiddenAsync();
        await CallMenuAsync(page);
        await page.Locator("#stop").TapAsync();
        await Expect(menu).ToBeVisibleAsync();

        Task<int> RoomAsync() => page.EvaluateAsync<int>("() => document.getElementById('score').clientHeight");

        Task SwipeAsync(string from, int down, int across = 0) => page.EvaluateAsync("""
            ([from, down, across]) => {
              const target = document.querySelector(from);
              const send = (type, x, y) => target.dispatchEvent(new PointerEvent(type, { bubbles: true, isPrimary: true, pointerType: 'touch', clientX: x, clientY: y }));
              send('pointerdown', 200, 200);
              send('pointerup', 200 + across, 200 + down);
              if (from === '#main') {
                target.click();
              }
            }
            """, new object[] { from, down, across });
    }

    /// <summary>Ответы программы приходят между нажатиями и не должны их терять.</summary>
    [Fact]
    public async Task Quick_tempo_presses_are_all_counted()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Pad);
        await OpenLessonAsync(page);
        await page.EvaluateAsync("""
            async () => {
              for (let press = 0; press < 40; press++) {
                document.querySelector("[data-tempo='1']").click();
                await new Promise((resolve) => setTimeout(resolve, press % 25));
              }
            }
            """);
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("100");
    }

    [Fact]
    public async Task Computer_keys_control_the_lesson()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Pad);
        await OpenLessonAsync(page);
        await page.Locator("[data-tempo='1']").ClickAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await page.Keyboard.PressAsync("ArrowRight");
        await page.Keyboard.PressAsync("ArrowLeft");
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("62");

        // Пробел не должен ещё раз нажать кнопку темпа, на которой остался фокус.
        await page.Keyboard.PressAsync("Space");
        await Expect(page.Locator("#stage")).ToContainTextAsync("отсчёт");
        await page.Keyboard.PressAsync("Space");
        await Expect(page.Locator("#stage")).ToHaveTextAsync("пауза");
        await Expect(page.Locator("#tempo-value")).ToHaveTextAsync("62");
        await page.Keyboard.PressAsync("Escape");
        await Expect(MainButton(page)).ToHaveTextAsync("Ещё раз");
    }
}
