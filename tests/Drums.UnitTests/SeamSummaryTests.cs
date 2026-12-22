using System.Collections.Immutable;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class SeamSummaryTests
{
    private static readonly Pad Floor = new(Drum.FloorTom);

    [Theory]
    [InlineData(0, 0, 1, 0)]
    [InlineData(50, 50, 1, 0)]
    [InlineData(0, 70, 0, 70)]
    [InlineData(40, -30, 0, -70)]
    public void Переход_чистый_когда_между_ударами_нет_лишней_паузы(int last, int first, int clean, int gap) =>
        Assert.Equal(new SeamSummary(1, clean, TimeSpan.FromMilliseconds(gap)), SeamSummary.Of([Pass(0, last), Pass(first, 0)]));

    [Fact]
    public void Пропущенное_начало_считается_переходом_но_не_чистым() =>
        Assert.Equal(new SeamSummary(1, 0, null), SeamSummary.Of([Pass(0, 0), Pass(null, 0)]));

    [Fact]
    public void После_отсчёта_перехода_нет() =>
        Assert.Equal(new SeamSummary(0, 0, null), SeamSummary.Of([Pass(0, 0), Pass(0, 0) with { IsJoined = false }]));

    private static PassResult Pass(int? first, int? last) => new(0, 60, true, IsJoined: true, new Score(
        HitWindows.Of(HitLevel.Beginner), [Note(0, first), Note(45, last)], []));

    private static ScoredNote Note(int tick, int? delta) => new(tick, new LessonNote(tick, Floor, Stroke.Normal, false), TimeSpan.Zero, delta is { } ms
        ? new NoteHit(Timing.Perfect, TimeSpan.FromMilliseconds(ms), 100, false)
        : new Missed());
}
