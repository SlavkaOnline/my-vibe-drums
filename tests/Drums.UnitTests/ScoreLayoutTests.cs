using Drums.App;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class ScoreLayoutTests
{
    // Ноты: 4 четверть, 8 восьмая, 6 шестнадцатая, точка после - с точкой. Паузы в скобках. Ребро: _ к следующей ноте.
    [Theory]
    [InlineData("4/4", "8", "x-x- x-x-", "4 4 4 4")]
    [InlineData("4/4", "8", "xxxx xxxx", "8_8_8_8 8_8_8_8")]
    [InlineData("4/4", "8", "-xxx x---", "(8)8 8_8 4 (4)")]
    [InlineData("4/4", "16", "xxxx x-xx xx-- x--x", "6_6_6_6 8_6_6 6_8. 8._6")]
    [InlineData("4/4", "16", "-x-- ---x x--- ----", "(6)8. (8)(6)6 4 (4)")]
    [InlineData("4/4", "8t", "xxx x-x x-- -xx", "8_8_8t 4 8t 4 (8)8_8t")]
    [InlineData("6/8", "8", "xxx x--", "8_8_8 4.")]
    [InlineData("3/4", "8", "---- --", "(1)")]
    public void Rhythm_notation(string time, string grid, string strokes, string expected)
    {
        var layout = Layout($"time: {time}\ngrid: {grid}\n[1]\nSD | {strokes} |");
        var bar = layout.Bars[0].Hands;
        var beat = time == "6/8" ? 18 : 12;

        var symbols = bar.Rests.Select(rest => (rest.Tick, Text: rest.Value switch { RestValue.Bar => "(1)", RestValue.Quarter => "(4)", RestValue.Eighth => "(8)", _ => "(6)" }))
            .Concat(bar.Chords.Select((chord, index) => (chord.Tick, Text:
                (chord.Flags switch { 0 => "4", 1 => "8", _ => "6" })
                + (chord.IsDotted ? "." : "")
                + (chord.Beam is not null && index + 1 < bar.Chords.Count && bar.Chords[index + 1].Beam == chord.Beam ? "_" : ""))))
            .OrderBy(symbol => symbol.Tick);
        var beats = symbols.GroupBy(symbol => symbol.Tick / beat).Select(group =>
            Spaced(group.Select(symbol => symbol.Text)) + (bar.Triplets.Exists(triplet => triplet.From == group.Key * beat) ? "t" : ""));

        Assert.Equal(expected, string.Join(' ', beats).Replace("_ ", "_"));
    }

    [Fact]
    public void Hands_share_one_stem_and_feet_have_their_own()
    {
        var bar = Layout("time: 4/4\ngrid: 8\n[1]\nBD | x--- ---- |\nHH | o--- ---- |\nSD.rim | X--- ---- |").Bars[0];

        Assert.Equal(
            [
                (Staff.PlaceOf(Drum.HiHat), HeadShape.Cross, true, Stroke.Normal),
                (Staff.PlaceOf(Drum.Snare), HeadShape.Cross, false, Stroke.Accent),
            ],
            bar.Hands.Chords[0].Heads.Select(head => (head.Place, head.Shape, head.IsOpen, head.Stroke)));
        Assert.Equal(Staff.PlaceOf(Drum.Kick), Assert.Single(bar.Feet.Chords[0].Heads).Place);
    }

    [Fact]
    public void Feet_have_their_own_rests_and_the_count_is_below()
    {
        // Последний такт упражнения с листка: заполнение на напольном томе.
        var bar = Layout("""
            time: 4/4
            grid: 16
            [1]
            HH | x-x- x-x- x--- ---- |
            SD | ---- x--- --x- ---- |
            FT | ---- ---- ---- xxxx |
            BD | x--- ---- x--- ---- |
            """).Bars[0];

        Assert.Empty(bar.Hands.Rests);
        Assert.Equal([new Rest(12, RestValue.Quarter), new Rest(36, RestValue.Quarter)], bar.Feet.Rests);
        Assert.Equal([0, 0, 0, 0, 24, 24, 36, 36, 36, 36], bar.Hands.Chords.Select(chord => chord.Beam));
        Assert.Equal("1 и 2 и 3 и 4 + и +", string.Join(' ', bar.Counts.Select(count => count.Text)));
    }

    [Fact]
    public void Silent_voice_writes_no_rests() =>
        Assert.Empty(Layout("time: 4/4\ngrid: 8\n[1]\nHH | xxxx xxxx |").Bars[0].Feet.Rests);

    [Fact]
    public void Head_points_to_its_note_in_the_score()
    {
        var lesson = Parse("time: 4/4\ngrid: 8\n[1-2]\nBD | x--- x--- |\nHH | xxxx xxxx |");
        var score = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), tick => lesson.TimeOf(0, tick, 60));
        var heads = ScoreLayout.Of(lesson).Bars.SelectMany((bar, index) =>
            bar.Hands.Chords.Concat(bar.Feet.Chords).SelectMany(chord => chord.Heads.Select(head => (Tick: (index * 48) + chord.Tick, Head: head)))).ToList();

        Assert.Equal(score.Notes.Count, heads.Select(head => head.Head.Note).Distinct().Count());
        Assert.All(heads, head =>
        {
            Assert.Equal(head.Tick, score.Notes[head.Head.Note].Tick);
            Assert.Equal(head.Head.Place, Staff.PlaceOf(score.Notes[head.Head.Note].Note.Pad.Drum));
        });
    }

    [Fact]
    public void Every_drum_has_its_own_place() =>
        Assert.Equal(Enum.GetValues<Drum>().Length, Enum.GetValues<Drum>().Select(Staff.PlaceOf).Distinct().Count());

    private static string Spaced(IEnumerable<string> symbols) =>
        symbols.Aggregate("", (line, symbol) => line + (line.Length > 0 && char.IsDigit(symbol[0]) && !line.EndsWith('_') && !line.EndsWith(')') ? " " : "") + symbol);

    private static ScoreLayout Layout(string text) => ScoreLayout.Of(Parse(text));

    private static Lesson Parse(string text) => Assert.IsType<ParsedLesson>(LessonFormat.Parse("title: Т\ntempo: 60\n" + text, "t").Value).Lesson;
}
