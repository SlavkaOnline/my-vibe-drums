using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Drums.BrowserTests;

/// <summary>Действия на странице, общие для тестов.</summary>
public static class PageSteps
{
    public const string Beat = "grid: 8\n[1-2]\nHH | x-x- x-x- |\nSD | --x- --x- |\nBD | x--- x--- |";

    public static TheoryData<int, int> Sizes => new()
    {
        { Browser.Phone.Width, Browser.Phone.Height },
        { Browser.PhoneAside.Width, Browser.PhoneAside.Height },
        { Browser.Pad.Width, Browser.Pad.Height },
    };

    public static ILocator MainButton(IPage page) => page.Locator("#main");

    public static ILocator Head(IPage page, int note) => page.Locator($".head[data-note='{note}']");

    /// <summary>Во время игры меню скрыто, и до его кнопок нужно ещё добраться.</summary>
    public static async Task CallMenuAsync(IPage page)
    {
        await Expect(page.Locator("#controls")).ToBeHiddenAsync();
        await page.Locator("#menu").TapAsync();
        await Expect(page.Locator("#controls")).ToBeVisibleAsync();
    }

    public static async Task OpenLessonAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Урок t" }).TapAsync();
        await Expect(page.Locator(".head").First).ToBeAttachedAsync();
    }

    public static async Task WaitForConditionAsync(this IPage page, Func<bool> condition)
    {
        for (var left = 1000; !condition(); left--)
        {
            Assert.True(left > 0, await page.Locator("#stage").TextContentAsync());
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    public static Task<bool> IsSeenAsync(IPage page, int bar, string kind = "data-bar") => page.EvaluateAsync<bool>("""
        ([kind, number]) => {
          const screen = document.getElementById('score').getBoundingClientRect();
          const isInside = (box) => box.left >= screen.left - 1 && box.right <= screen.right + 1 && box.top >= screen.top - 1 && box.bottom <= screen.bottom + 1;
          return [...document.querySelectorAll(`[${kind}='${number}']`)].some((bar) => {
            const heads = [...bar.querySelectorAll('.head')];
            return heads.length > 0 && heads.every((head) => isInside(head.getBoundingClientRect()));
          });
        }
        """, new object[] { kind, bar });
}
