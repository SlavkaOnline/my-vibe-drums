using Drums.App;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class HitFilterTests
{
    private static readonly DrumKit Kit = DrumKit.Empty
        .Assign(new(Drum.Snare), [38, 39])
        .Assign(new(Drum.Snare, Zone.Rim), [40]);

    [Fact]
    public void Повтор_той_же_зоны_отсеивается_до_конца_интервала() =>
        Assert.Equal([0, 30], Passed(new(0, 30), (0, 38, 100), (29, 38, 100), (30, 38, 100)));

    [Fact]
    public void Другая_нота_той_же_зоны_тоже_повтор() =>
        Assert.Equal([0], Passed(new(0, 30), (0, 38, 100), (10, 39, 100)));

    [Fact]
    public void Другая_зона_не_повтор() =>
        Assert.Equal([0, 10], Passed(new(0, 30), (0, 38, 100), (10, 40, 100)));

    [Fact]
    public void Слабый_удар_отсеивается_и_не_заслоняет_следующий() =>
        Assert.Equal([5], Passed(new(20, 30), (0, 38, 19), (5, 38, 20)));

    [Fact]
    public void Нулевые_пороги_выключают_фильтр() =>
        Assert.Equal([0, 1, 1], Passed(new(0, 0), (0, 38, 1), (1, 38, 1), (1, 38, 1)));

    [Fact]
    public void Проверка_раскладки_считает_отсеянное()
    {
        var setup = KitSetup.Start(Kit, new FilterSettings(0, 30))
            .Apply(Hit(0, 38, 100))
            .Apply(Hit(5, 38, 100));

        Assert.Equal(1, setup.Filtered);
        Assert.Equal(new KnownPad(new Pad(Drum.Snare)), setup.LastHit?.Value);
    }

    private static List<int> Passed(FilterSettings settings, params (int At, int Note, int Velocity)[] hits)
    {
        var filter = HitFilter.Start(settings);
        var passed = new List<int>();
        foreach (var (at, note, velocity) in hits)
        {
            var hit = Hit(at, note, velocity);
            (filter, var verdict) = filter.Check(hit, Kit.Recognize(note, null));
            if (verdict is HitPassed)
            {
                passed.Add(at);
            }
        }

        return passed;
    }

    private static NoteStruck Hit(int at, int note, int velocity) => new(TimeSpan.FromMilliseconds(at), 10, note, velocity);
}
