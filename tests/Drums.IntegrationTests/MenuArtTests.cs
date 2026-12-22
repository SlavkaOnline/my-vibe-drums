using Drums.Tui;
using Spectre.Console;

namespace Drums.IntegrationTests;

public sealed class MenuArtTests
{
    [Fact]
    public void Drums_leave_room_for_the_menu()
    {
        var art = MenuArt.For(80, 24);

        Assert.InRange(art.Count, 5, 10);
        Assert.All(art, line => Assert.InRange(Markup.Remove(line).Length, 1, 80));
    }

    [Theory]
    [InlineData(80, 20)]
    [InlineData(40, 40)]
    public void Small_window_shows_only_the_menu(int width, int height) => Assert.Empty(MenuArt.For(width, height));
}
