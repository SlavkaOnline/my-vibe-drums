using System.Text.RegularExpressions;
using Drums.Core;

namespace Drums.UnitTests;

public sealed partial class LessonFormatTests
{
    private const string Header = "title: Т\ntempo: 80\ntime: 4/4\n";

    [Fact]
    public void Повтор_одним_блоком_даёт_отдельные_такты()
    {
        var lesson = Parse(Header + """
            [1-3]
            BD | x--- ---- x--- ---- |
            [4]
            SD | xxxx ---- ---- ---- |
            """);

        Assert.Equal([2, 2, 2, 4], lesson.Bars.Select(bar => bar.Notes.Count));
    }

    [Fact]
    public void Обозначения_ударов_и_зон()
    {
        var bar = Parse(Header + """
            grid: 8
            [1]
            HH     | xoXO ---- |
            HF     | ---- x--- |
            SD     | -g-- ---- |
            SD.rim | --x- ---- |
            RD.bell| ---- -x-- |
            """).Bars[0];

        Assert.Equal(
            [
                new(0, new Pad(Drum.HiHat, Zone.Main, Opening.Closed), Stroke.Normal, false),
                new(6, new Pad(Drum.HiHat, Zone.Main, Opening.Open), Stroke.Normal, false),
                new(6, new Pad(Drum.Snare), Stroke.Ghost, false),
                new(12, new Pad(Drum.HiHat, Zone.Main, Opening.Closed), Stroke.Accent, false),
                new(12, new Pad(Drum.Snare, Zone.Rim), Stroke.Normal, true),
                new(18, new Pad(Drum.HiHat, Zone.Main, Opening.Open), Stroke.Accent, false),
                new(24, new Pad(Drum.HiHatPedal), Stroke.Normal, false),
                new(30, new Pad(Drum.Ride, Zone.Bell), Stroke.Normal, true),
            ],
            bar.Notes);
    }

    [Fact]
    public void Строгие_зоны_делают_обязательной_каждую_зону()
    {
        const string bars = "[1]\nSD | x--- ---- ---- ---- |";

        Assert.False(Parse(Header + bars).Bars[0].Notes[0].ZoneRequired);
        Assert.True(Parse(Header + "strict-zones: true\n" + bars).Bars[0].Notes[0].ZoneRequired);
    }

    [Theory]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nSD | x--- |", 5, "ожидается 16 долей, указано 4")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nSD | x-z- ---- ---- ---- |", 5, "«z»")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nSD | o--- ---- ---- ---- |", 5, "только у хай-хэта")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nXX | x--- ---- ---- ---- |", 5, "«XX»")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nBD.rim | x--- ---- ---- ---- |", 5, "«BD.rim»")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\nSD | x--- ---- ---- ---- |\nSD.rim | x--- ---- ---- ---- |", 6, "одной доле")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1]\n[3]", 5, "ожидается такт 2")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1-2]\n[2]", 5, "ожидается такт 3")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\n[1-99999999]", 4, "не больше")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\nтемп: 3\n[1]", 4, "«темп»")]
    [InlineData("title: Т\ntempo: 500\ntime: 4/4\n[1]", 2, "от 30 до 240")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/3\n[1]", 3, "4 или 8")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4\ngrid: 7\n[1]", 4, "8, 16, 8t или 16t")]
    [InlineData("title: Т\ntempo: 80\ntime: 5/8\ngrid: 8t\n[1]", 5, "не делится")]
    [InlineData("tempo: 80\ntime: 4/4\n[1]", 1, "title")]
    [InlineData("title: Т\ntempo: 80\ntime: 4/4", 3, "нет ни одного такта")]
    public void Ошибка_указывает_строку_и_причину(string text, int line, string reason)
    {
        var error = Assert.Single(Assert.IsType<InvalidLesson>(LessonFormat.Parse(text, "t").Value).Errors);

        Assert.Equal(line, error.Line);
        Assert.Contains(reason, error.Reason);
    }

    [Fact]
    public void Все_ошибки_файла_видны_сразу()
    {
        var result = LessonFormat.Parse("title: Т\ntempo: быстро\ntime: 4/4\n[1]\nSD | x |\nQQ | x |", "t");

        Assert.Equal([2, 5, 6], Assert.IsType<InvalidLesson>(result.Value).Errors.Select(error => error.Line));
    }

    [Fact]
    public void Записанный_урок_читается_таким_же()
    {
        var lesson = Parse("""
            title: Всё сразу
            id: all
            tempo: 100
            time: 4/4
            strict-zones: true
            origin: generated
            source: rock
            source-bars: 3-4
            reason: пропуски
            target-tempo: 120
            [1-2]
            HH      | x-X- o-O- x-x- x-x- |
            HH.edge | -x-- ---- ---- ---- |
            SD      | ---- g--- ---- ---- |
            [3] grid: 8t
            T1      | xxx --- xxx --- |
            [4] grid: 16t
            FT.rim  | xxxxxx ------ ------ ------ |
            [5]
            """);

        var text = LessonFormat.Write(lesson);

        Assert.Equivalent(lesson, Parse(text), strict: true);
        Assert.Contains("[1-2]", text);
    }

    [Fact]
    public void Примеры_из_документации_читаются()
    {
        var examples = DrumBlock().Matches(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "lesson-format.md")));

        Assert.NotEmpty(examples);
        Assert.All(examples, example => Parse(example.Groups[1].Value));
    }

    private static Lesson Parse(string text) =>
        LessonFormat.Parse(text, "t") switch
        {
            ParsedLesson parsed => parsed.Lesson,
            InvalidLesson invalid => throw new InvalidOperationException(string.Join('\n', invalid.Errors)),
        };

    [GeneratedRegex("```drum\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex DrumBlock();
}
