using Drums.App;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class KitSetupTests
{
    private static readonly Pad HatClosed = new(Drum.HiHat, Zone.Main, Opening.Closed);
    private static readonly Pad HatOpen = new(Drum.HiHat, Zone.Main, Opening.Open);

    [Fact]
    public void Без_подтверждения_ничего_не_назначается()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 36, 36);

        Assert.True(setup.Kit.IsEmpty);
        Assert.Equal(36, Assert.IsType<HeardNotes>(setup.Reading.Value).Notes[0].Note);
    }

    [Fact]
    public void Подтверждение_тишины_не_пропускает_зону()
    {
        var setup = KitSetup.Start(DrumKit.Empty).Press(SetupKey.Confirm);

        Assert.Equal("Бочка", setup.Step.Title);
    }

    [Fact]
    public void Из_нескольких_нот_берётся_самая_частая()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 41, 36, 36).Press(SetupKey.Confirm);

        Assert.Equal([new(36, new Pad(Drum.Kick))], setup.Kit.Pads);
    }

    [Fact]
    public void Можно_взять_все_услышанные_ноты()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 35, 36).Press(SetupKey.ConfirmAll);

        Assert.Equal([35, 36], setup.Kit.NotesOf(new Pad(Drum.Kick)));
    }

    [Fact]
    public void Занятая_нота_не_переходит_без_второго_подтверждения()
    {
        var asked = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 36).Press(SetupKey.Confirm);

        Assert.Equal(new Pad(Drum.Kick), Assert.IsType<ConfirmReplace>(asked.Stage.Value).Owner);
        Assert.Equal([new(36, new Pad(Drum.Kick))], asked.Kit.Pads);
        Assert.Equal([new(36, new Pad(Drum.Kick))], asked.Press(SetupKey.Replay).Kit.Pads);
        Assert.Equal([new(36, new Pad(Drum.Snare))], asked.Press(SetupKey.Confirm).Kit.Pads);
    }

    [Fact]
    public void Перенастройка_одной_зоны_не_трогает_остальные()
    {
        var kit = DrumKit.Empty.Assign(new(Drum.Kick), [36]).Assign(new(Drum.Snare), [38]);

        var setup = Hit(KitSetup.Start(kit).Press(SetupKey.Confirm), 35).Press(SetupKey.Confirm);

        Assert.IsType<Reviewing>(setup.Stage.Value);
        Assert.Equal([new(35, new Pad(Drum.Kick)), new(38, new Pad(Drum.Snare))], setup.Kit.Pads);
    }

    [Fact]
    public void Без_изменений_о_сохранении_не_спрашивают()
    {
        var kit = DrumKit.Empty.Assign(new(Drum.Kick), [36]);

        Assert.Equal(new SetupClosed(Save: false), KitSetup.Start(kit).Press(SetupKey.Leave).Stage.Value);
    }

    [Theory]
    [InlineData(127, 0)]
    [InlineData(0, 127)]
    public void Закрытое_положение_педали_то_в_котором_её_держат(int closed, int open)
    {
        var setup = At("Педаль хай-хэта, ход");
        foreach (var value in (int[])[open, closed, open, closed])
        {
            setup = setup.Apply(new ControlMoved(default, 10, 4, value));
        }

        Assert.Equal(new PedalRange(4, closed, open), setup.Press(SetupKey.Confirm).Kit.Pedal);
    }

    [Fact]
    public void Разные_ноты_хай_хэта_определяют_открытие_сами()
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [46]);

        Assert.Equal(new KnownPad(HatClosed), kit.Recognize(42, null).Value);
        Assert.Equal(new KnownPad(HatOpen), kit.Recognize(46, null).Value);
    }

    [Theory]
    [InlineData(127, Opening.Closed)]
    [InlineData(80, Opening.Closed)]
    [InlineData(40, Opening.Open)]
    [InlineData(null, Opening.None)]
    public void При_общей_ноте_открытие_определяет_педаль(int? pedal, Opening expected)
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [42]) with { Pedal = new PedalRange(4, 127, 0) };

        Assert.Equal(new KnownPad(HatClosed with { Opening = expected }), kit.Recognize(42, pedal).Value);
    }

    [Fact]
    public void Порог_открытия_настраивается()
    {
        Assert.Equal(Opening.Open, new PedalRange(4, 127, 0, 0.2).At(90));
        Assert.Equal(Opening.Closed, new PedalRange(4, 127, 0, 0.8).At(90));
    }

    [Fact]
    public void Очистка_открытого_хай_хэта_оставляет_закрытый()
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [42]).Clear(HatOpen);

        Assert.Equal([new(42, HatClosed)], kit.Pads);
    }

    [Fact]
    public void Ошибочное_назначение_исправляется_возвратом_назад()
    {
        var wrong = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 41).Press(SetupKey.Confirm);

        var back = wrong.Press(SetupKey.Previous);
        var corrected = Hit(back, 38).Press(SetupKey.Confirm);

        Assert.Equal("Малый, центр", back.Step.Title);
        Assert.Equal(wrong.Kit.Pads, back.Kit.Pads);
        Assert.Equal([new(36, new Pad(Drum.Kick)), new(38, new Pad(Drum.Snare))], corrected.Kit.Pads);
        Assert.Equal("Малый, обод", corrected.Step.Title);
    }

    [Fact]
    public void Назад_можно_вернуться_и_от_вопроса_о_занятой_ноте()
    {
        var asked = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 36).Press(SetupKey.Confirm);

        var back = asked.Press(SetupKey.Previous);

        Assert.Equal("Бочка", back.Step.Title);
        Assert.IsType<Listening>(back.Stage.Value);
        Assert.Equal([new(36, new Pad(Drum.Kick))], back.Kit.Pads);
    }

    [Fact]
    public void От_первой_зоны_назад_идти_некуда()
    {
        Assert.Equal("Бочка", KitSetup.Start(DrumKit.Empty).Press(SetupKey.Previous).Step.Title);
    }

    [Theory]
    [InlineData(Drum.HiHat, Zone.Main, Opening.Closed, "(bow)")]
    [InlineData(Drum.HiHat, Zone.Edge, Opening.Closed, "(edge)")]
    [InlineData(Drum.HiHat, Zone.Main, Opening.Open, "(bow)")]
    [InlineData(Drum.HiHat, Zone.Edge, Opening.Open, "(edge)")]
    [InlineData(Drum.HiHatPedal, Zone.Main, Opening.None, "(pedal)")]
    [InlineData(Drum.Crash, Zone.Main, Opening.None, "(bow)")]
    [InlineData(Drum.Crash, Zone.Edge, Opening.None, "(edge)")]
    [InlineData(Drum.Ride, Zone.Main, Opening.None, "(bow)")]
    [InlineData(Drum.Ride, Zone.Edge, Opening.None, "(edge)")]
    public void Зоны_тарелок_подписаны_как_на_модуле(Drum drum, Zone zone, Opening opening, string label)
    {
        var step = KitSetup.Steps.Single(step => step is AssignPad assign && assign.Pad == new Pad(drum, zone, opening));

        Assert.EndsWith(label, step.Title);
    }

    [Fact]
    public void Незаконченную_настройку_можно_продолжить_с_того_же_места()
    {
        var stopped = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 38).Press(SetupKey.Confirm);

        var asked = KitSetup.Start(DrumKit.Empty, draft: stopped.Draft);
        var resumed = asked.Press(SetupKey.Confirm);

        Assert.True(asked.Kit.IsEmpty);
        Assert.Equal(stopped.Kit.Pads, resumed.Kit.Pads);
        Assert.Equal("Малый, обод", resumed.Step.Title);
        Assert.IsType<Listening>(resumed.Stage.Value);
    }

    [Fact]
    public void Черновик_живёт_пока_игрок_не_решит_его_судьбу()
    {
        var draft = Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm).Draft;
        var asked = KitSetup.Start(DrumKit.Empty, draft: draft);

        Assert.Equal(draft, asked.Draft);
        Assert.Equal(draft, asked.Press(SetupKey.Leave).Draft);
        Assert.Null(asked.Press(SetupKey.Clear).Draft);
    }

    private static KitSetup At(string title)
    {
        var setup = KitSetup.Start(DrumKit.Empty);
        while (setup.Step.Title != title)
        {
            setup = setup.Press(SetupKey.Next);
        }

        return setup;
    }

    private static KitSetup Hit(KitSetup setup, params int[] notes) =>
        notes.Aggregate(setup, (state, note) => state.Apply(new NoteStruck(default, 10, note, 100)));
}
