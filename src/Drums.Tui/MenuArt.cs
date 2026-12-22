using System.Collections.Immutable;
using Spectre.Console;

namespace Drums.Tui;

/// <summary>Барабанная установка над главным меню.</summary>
public static class MenuArt
{
    // Само меню с заголовком и возможным сообщением над ним.
    private const int MenuHeight = 14;

    private static readonly ImmutableList<string> Cymbals =
    [
        @"    ________                                 ________    ",
        @"   '---++---'                               '---++---'   ",
        @"                                                         ",
        @"=====#=====                                              ",
    ];

    private static readonly ImmutableList<string> Drums =
    [
        @"                                                         ",
        @"                .--------.   .--------.                  ",
        @"       ||       |--------|   |--------|         ||       ",
        @"       ||       '--------'   '--------'         ||       ",
        @"     | ||            .-----------.              ||       ",
        @"     | || .-------. /             \ .---------. ||       ",
        @"     | || |-------||   D R U M S   ||---------| ||       ",
        @"     | || '---+---' \             / |         | ||       ",
        @"    /|\/\    /|\     '-----------'  '-|-----|-' /\       ",
    ];

    /// <summary>Строки с разметкой. Пусто, если окно мало и рисунок вытеснил бы меню.</summary>
    public static ImmutableList<string> For(int width, int height) =>
        width < Drums[0].Length || height < Drums.Count + MenuHeight ? [] : [.. Drums.Select(Row)];

    private static string Row(string drums, int row) => string.Concat(drums.Select((symbol, column) =>
        row < Cymbals.Count && Cymbals[row][column] is not ' ' and var cymbal ? $"[yellow]{cymbal}[/]"
        : symbol is '|' or '/' or '\\' && row >= 2 && column is < 9 or > 46 ? $"[grey]{symbol}[/]"
        : Markup.Escape($"{symbol}")));
}
