using Drums.App;
using Drums.Core;
using Drums.Infrastructure;
using Drums.TestKit;
using Microsoft.Playwright;
using static Drums.BrowserTests.PageSteps;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

public sealed class ScoreDrawingTests(Browser browser)
{
    private readonly StopwatchClock _clock = new();

    /// <summary>На каждом стартовом уроке нарисовано ровно то, что решила общая разметка.</summary>
    [Fact]
    public async Task Every_starter_lesson_is_drawn_as_laid_out()
    {
        var home = Directory.CreateTempSubdirectory("drums-page-").FullName;
        try
        {
            var lessons = new FileLessonLibrary(home).Load().Select(entry => Assert.IsType<ReadyLesson>(entry.Value).Lesson).ToArray();
            Assert.NotEmpty(lessons);
            await using var stand = await new WebStand(_clock, lessons).StartAsync();
            var page = await browser.OpenAsync(stand.Link, Browser.Pad);
            foreach (var lesson in lessons)
            {
                await page.Locator("#lesson-list button").Filter(new() { Has = page.GetByText(lesson.Title, new() { Exact = true }) }).TapAsync();
                await Expect(page.Locator("#title")).ToHaveTextAsync(lesson.Title);
                var bars = ScoreLayout.Of(lesson).Bars;
                var voices = bars.SelectMany(bar => (Voice[])[bar.Hands, bar.Feet]).ToList();
                var heads = voices.SelectMany(voice => voice.Chords).SelectMany(chord => chord.Heads).OrderBy(head => head.Note).ToList();

                Assert.Equal(
                    heads.Select(head => $"{head.Note}:{head.Place}"),
                    (await page.Locator(".head").EvaluateAllAsync<string[]>("all => all.map(head => `${head.dataset.note}:${head.dataset.place}`)")).OrderBy(head => int.Parse(head.Split(':')[0])));
                await Expect(page.Locator(".open")).ToHaveCountAsync(heads.Count(head => head.IsOpen));
                await Expect(page.Locator("[data-rest]")).ToHaveCountAsync(voices.Sum(voice => voice.Rests.Count));
                await Expect(page.Locator(".flag")).ToHaveCountAsync(voices.SelectMany(voice => voice.Chords).Where(chord => chord.Beam is null).Sum(chord => chord.Flags));
                await Expect(page.Locator(".bar")).ToHaveCountAsync(bars.Count);

                // Одновременные ноты стоят на одной вертикали.
                Assert.True(await page.EvaluateAsync<bool>("""
                    () => [...document.querySelectorAll('.bar')].every((bar) => {
                      const xs = [...bar.querySelectorAll('.head')].map((head) => Number(head.getAttribute('transform').match(/\(([\d.]+)/)[1]));
                      const sorted = [...new Set(xs.map((x) => Math.round(x * 10) / 10))].sort((a, b) => a - b);
                      return sorted.every((x, index) => index === 0 || x - sorted[index - 1] > 11);
                    })
                    """), lesson.Title);
                await page.Locator("#back").TapAsync();
                await Expect(page.Locator("#lessons")).ToBeVisibleAsync();
            }
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }
}
