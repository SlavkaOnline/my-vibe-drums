namespace Drums.Tui;

/// <summary>Символы нот. Музыкальный блок Unicode не используется: его нет во многих шрифтах терминала.</summary>
public sealed record ScoreGlyphs(
    char Line, char BarLine, char EndLine, char Stem, char StemOnLine,
    char Beam, char BeamStart, char BeamMiddle, char BeamEnd, char LowStart, char LowMiddle, char LowEnd, char SecondStart, char SecondMiddle, char SecondEnd,
    char Oval, char Cross, char EdgeCross, char Open, char Accent, char Dot,
    char BarRest, char QuarterRest, char EighthRest,
    char Perfect, char Early, char Late, char Wrong, char Extra, char Cursor)
{
    public static ScoreGlyphs Unicode { get; } = new(
        '─', '│', '║', '│', '┼',
        '━', '┍', '┯', '┑', '┕', '┷', '┙', '┝', '┿', '┥',
        '●', 'x', 'X', '○', '>', '.',
        '▀', 'ξ', '7',
        '✓', '‹', '›', '✗', '+', '▼');

    public static ScoreGlyphs Ascii { get; } = new(
        '-', '|', '#', '|', '|',
        '=', '+', '+', '+', '+', '+', '+', '+', '+', '+',
        '@', 'x', 'X', 'o', '>', '.',
        '=', 'z', '7',
        'v', '<', '>', '!', '+', 'V');
}
