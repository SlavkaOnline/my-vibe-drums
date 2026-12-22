using Drums.Core;

namespace Drums.UnitTests;

public sealed class LessonTimeTests
{
    [Theory]
    [InlineData("4/4", "16", "-x-- ---- ---- ----", 125)]
    [InlineData("4/4", "8", "-x-- ----", 250)]
    [InlineData("4/4", "8t", "--- -x- --- ---", 666.6667)]
    [InlineData("4/4", "16t", "-x---- ------ ------ ------", 83.3333)]
    [InlineData("6/8", "8", "--- x--", 750)]
    [InlineData("3/4", "8", "---- -x", 1250)]
    public void Доля_звучит_в_своё_время_при_120(string time, string grid, string cells, double milliseconds)
    {
        var lesson = Parse($"title: Т\ntempo: 120\ntime: {time}\ngrid: {grid}\n[1]\nSD | {cells} |");

        Assert.Equal(milliseconds, lesson.TimeOf(0, lesson.Bars[0].Notes[0].Tick, 120).TotalMilliseconds, 0.001);
    }

    [Fact]
    public void После_смены_сетки_такты_не_сдвигаются()
    {
        var lesson = Parse("""
            title: Т
            tempo: 60
            time: 4/4
            [1]
            SD | xxxx xxxx xxxx xxxx |
            [2] grid: 8t
            SD | xxx xxx xxx xxx |
            [3]
            SD | x--- ---- ---- ---- |
            """);

        Assert.Equal(TimeSpan.FromSeconds(4), lesson.TimeOf(1, 0, 60));
        Assert.Equal(TimeSpan.FromSeconds(8), lesson.TimeOf(2, 0, 60));
    }

    private static Lesson Parse(string text) => Assert.IsType<ParsedLesson>(LessonFormat.Parse(text, "t").Value).Lesson;
}
