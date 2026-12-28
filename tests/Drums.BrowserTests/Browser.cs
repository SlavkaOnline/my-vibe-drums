global using Drums.IntegrationTests;
global using Xunit;

using Drums.BrowserTests;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Browser))]

namespace Drums.BrowserTests;

/// <summary>WebKit, ближайший к Safari движок. Один на все тесты.</summary>
public sealed class Browser : IAsyncLifetime
{
    public static readonly ViewportSize Phone = new() { Width = 390, Height = 664 };
    public static readonly ViewportSize PhoneAside = new() { Width = 844, Height = 340 };
    public static readonly ViewportSize Pad = new() { Width = 1180, Height = 820 };

    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private string? _missing;

    public async ValueTask InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        try
        {
            _browser = await _playwright.Webkit.LaunchAsync();
        }
        catch (PlaywrightException error) when (error.Message.Contains("Executable doesn't exist", StringComparison.Ordinal))
        {
            _missing = "Нет браузера для тестов. Установите: npx playwright@1.66.1 install webkit";
        }
    }

    public async Task<IPage> OpenAsync(string link, ViewportSize size, string? script = null)
    {
        Assert.SkipWhen(_missing is not null, _missing ?? "");
        var context = await _browser!.NewContextAsync(new() { ViewportSize = size, HasTouch = true, DeviceScaleFactor = 2 });
        context.SetDefaultTimeout(8000);
        if (script is not null)
        {
            await context.AddInitScriptAsync(script);
        }

        var page = await context.NewPageAsync();
        await page.GotoAsync(link);
        return page;
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
    }
}
