using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;
using Microsoft.Playwright;
using static Drums.BrowserTests.PageSteps;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

public sealed class LessonListTests(Browser browser)
{
    private const string Beat = PageSteps.Beat;
    private readonly StopwatchClock _clock = new();

    [Fact]
    public async Task Wrong_key_asks_for_the_link()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync($"http://localhost:{stand.Port}/", Browser.Phone);

        await Expect(page.GetByText("Нужна ссылка с ключом")).ToBeVisibleAsync();
        await Expect(page.Locator("#lessons")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Lesson_is_picked_from_the_list_next_to_a_broken_file()
    {
        await using var stand = new WebStand(_clock, WebStand.Lesson(Beat));
        stand.Lessons.Entries = stand.Lessons.Entries.Add(new BrokenLesson("bad.drum", [new LessonError(3, "нет темпа")]));
        await stand.StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await Expect(page.GetByText("bad.drum: строка 3: нет темпа")).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Урок t" }).TapAsync();
        await Expect(page.Locator("#title")).ToHaveTextAsync("Урок t");
        await Expect(page.Locator(".head")).ToHaveCountAsync(16);
        await Expect(MainButton(page)).ToHaveTextAsync("Играть");

        await page.Locator("#back").TapAsync();
        await Expect(page.Locator("#lessons")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Restarted_program_is_found_again()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await Expect(page.Locator("#lessons")).ToBeVisibleAsync();
        await stand.StopAsync();
        await Expect(page.Locator("#offline")).ToBeVisibleAsync();

        await stand.StartAsync(stand.Port);
        await Expect(page.Locator("#offline")).ToBeHiddenAsync();
        await OpenLessonAsync(page);
    }

    [Fact]
    public async Task Missing_kit_is_explained_on_the_page()
    {
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        stand.Inputs.Ports = [];
        var page = await browser.OpenAsync(stand.Link, Browser.Phone);
        await OpenLessonAsync(page);
        await MainButton(page).TapAsync();

        await Expect(page.Locator("#note")).ToContainTextAsync("Установка не подключена");
        await Expect(MainButton(page)).ToHaveTextAsync("Играть");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Screen_is_kept_on_or_the_player_is_warned(bool isPossible)
    {
        var script = isPossible
            ? "window.locks = 0; Object.defineProperty(navigator, 'wakeLock', { value: { request: async () => { locks++; return { released: false, release: async () => { locks--; } }; } } });"
            : "delete Navigator.prototype.wakeLock; Object.defineProperty(navigator, 'maxTouchPoints', { value: 5 });";
        await using var stand = await new WebStand(_clock, WebStand.Lesson(Beat)).StartAsync();
        var page = await browser.OpenAsync(stand.Link, Browser.Pad, script);
        await OpenLessonAsync(page);
        if (!isPossible)
        {
            await Expect(page.Locator("#hint")).ToContainTextAsync("Автоблокировка");
            await page.Locator("#hint-close").TapAsync();
            await Expect(page.Locator("#hint")).ToBeHiddenAsync();
            return;
        }

        await Expect(page.Locator("#hint")).ToBeHiddenAsync();
        await MainButton(page).TapAsync();
        await page.WaitForFunctionAsync("() => locks === 1");
        await CallMenuAsync(page);
        await MainButton(page).TapAsync();
        await page.WaitForFunctionAsync("() => locks === 0");
    }
}
