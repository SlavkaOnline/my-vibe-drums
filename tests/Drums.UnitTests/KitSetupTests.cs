using Drums.App;
using Drums.Core;

namespace Drums.UnitTests;

public sealed class KitSetupTests
{
    private static readonly Pad HatClosed = new(Drum.HiHat, Zone.Main, Opening.Closed);
    private static readonly Pad HatOpen = new(Drum.HiHat, Zone.Main, Opening.Open);

    [Fact]
    public void Nothing_is_assigned_without_confirmation()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 36, 36);

        Assert.True(setup.Kit.IsEmpty);
        Assert.Equal(36, Assert.IsType<HeardNotes>(setup.Reading.Value).Notes[0].Note);
    }

    [Fact]
    public void Confirming_silence_does_not_skip_the_zone()
    {
        var setup = KitSetup.Start(DrumKit.Empty).Press(SetupKey.Confirm);

        Assert.Equal("Бочка", setup.Step.Title);
    }

    [Fact]
    public void Most_frequent_of_several_notes_is_taken()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 41, 36, 36).Press(SetupKey.Confirm);

        Assert.Equal([new(36, new Pad(Drum.Kick))], setup.Kit.Pads);
    }

    [Fact]
    public void All_heard_notes_can_be_taken()
    {
        var setup = Hit(KitSetup.Start(DrumKit.Empty), 35, 36).Press(SetupKey.ConfirmAll);

        Assert.Equal([35, 36], setup.Kit.NotesOf(new Pad(Drum.Kick)));
    }

    [Fact]
    public void Taken_note_does_not_move_without_a_second_confirmation()
    {
        var asked = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 36).Press(SetupKey.Confirm);

        Assert.Equal(new Pad(Drum.Kick), Assert.IsType<ConfirmReplace>(asked.Stage.Value).Owner);
        Assert.Equal([new(36, new Pad(Drum.Kick))], asked.Kit.Pads);
        Assert.Equal([new(36, new Pad(Drum.Kick))], asked.Press(SetupKey.Replay).Kit.Pads);
        Assert.Equal([new(36, new Pad(Drum.Snare))], asked.Press(SetupKey.Confirm).Kit.Pads);
    }

    [Fact]
    public void Reassigning_one_zone_leaves_the_others()
    {
        var kit = DrumKit.Empty.Assign(new(Drum.Kick), [36]).Assign(new(Drum.Snare), [38]);

        var setup = Hit(KitSetup.Start(kit).Press(SetupKey.Confirm), 35).Press(SetupKey.Confirm);

        Assert.IsType<Reviewing>(setup.Stage.Value);
        Assert.Equal([new(35, new Pad(Drum.Kick)), new(38, new Pad(Drum.Snare))], setup.Kit.Pads);
    }

    [Fact]
    public void No_changes_means_no_save_question()
    {
        var kit = DrumKit.Empty.Assign(new(Drum.Kick), [36]);

        Assert.Equal(new SetupClosed(Save: false), KitSetup.Start(kit).Press(SetupKey.Leave).Stage.Value);
    }

    [Fact]
    public void Different_hi_hat_notes_define_opening_themselves()
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [46]);

        Assert.Equal(new KnownPad(HatClosed), kit.Recognize(42).Value);
        Assert.Equal(new KnownPad(HatOpen), kit.Recognize(46).Value);
    }

    [Fact]
    public void Opening_is_unknown_for_a_shared_note()
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [42]);

        Assert.Equal(new KnownPad(HatClosed with { Opening = Opening.None }), kit.Recognize(42).Value);
    }

    [Theory]
    [InlineData("Хай-хэт закрытый (bow)", 46, true)]
    [InlineData("Хай-хэт закрытый (bow)", 42, false)]
    [InlineData("Хай-хэт открытый, край (edge)", 22, true)]
    [InlineData("Хай-хэт открытый, край (edge)", 26, false)]
    [InlineData("Хай-хэт закрытый (bow)", 99, false)]
    [InlineData("Малый, центр", 46, false)]
    public void Hi_hat_note_of_the_opposite_pedal_position_raises_a_doubt(string title, int note, bool expected) =>
        Assert.Equal(expected, Hit(At(title), note).IsPedalDoubtful);

    [Fact]
    public void Swapped_open_and_closed_hi_hat_is_fixed_by_assigning_again()
    {
        var swapped = DrumKit.Empty.Assign(HatClosed, [46]).Assign(HatOpen, [42]);

        var corrected = swapped.Assign(HatClosed, [42]).Assign(HatOpen, [46]);

        Assert.Equal([new(42, HatClosed), new(46, HatOpen)], corrected.Pads);
    }

    [Theory]
    [InlineData("CR | x--- x--- |", Drum.Crash)]
    [InlineData("SD | x--- x--- |", Drum.Crash)]
    [InlineData("CR | x--- ---- |\nC2 | ---- x--- |", Drum.Crash2)]
    public void Second_crash_differs_only_in_lessons_that_have_it(string bar, Drum expected)
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse($"title: Т\ntempo: 60\ntime: 2/4\n[1]\n{bar}", "t").Value).Lesson;
        var kit = DrumKit.Empty.Assign(new(Drum.Crash), [49]).Assign(new(Drum.Crash2, Zone.Edge), [52]);

        Assert.Equal([new(49, new Pad(Drum.Crash)), new(52, new Pad(expected, Zone.Edge))], kit.For(lesson).Pads);
    }

    [Fact]
    public void Clearing_open_hi_hat_keeps_the_closed_one()
    {
        var kit = DrumKit.Empty.Assign(HatClosed, [42]).Assign(HatOpen, [42]).Clear(HatOpen);

        Assert.Equal([new(42, HatClosed)], kit.Pads);
    }

    [Fact]
    public void Wrong_assignment_is_fixed_by_going_back()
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
    public void Can_go_back_from_the_taken_note_question()
    {
        var asked = Hit(Hit(KitSetup.Start(DrumKit.Empty), 36).Press(SetupKey.Confirm), 36).Press(SetupKey.Confirm);

        var back = asked.Press(SetupKey.Previous);

        Assert.Equal("Бочка", back.Step.Title);
        Assert.IsType<Listening>(back.Stage.Value);
        Assert.Equal([new(36, new Pad(Drum.Kick))], back.Kit.Pads);
    }

    [Fact]
    public void Cannot_go_back_from_the_first_zone()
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
    [InlineData(Drum.Crash2, Zone.Main, Opening.None, "(bow)")]
    [InlineData(Drum.Crash2, Zone.Edge, Opening.None, "(edge)")]
    [InlineData(Drum.Ride, Zone.Main, Opening.None, "(bow)")]
    [InlineData(Drum.Ride, Zone.Edge, Opening.None, "(edge)")]
    public void Cymbal_zones_are_named_as_on_the_module(Drum drum, Zone zone, Opening opening, string label)
    {
        var step = KitSetup.Steps.Single(step => step.Pad == new Pad(drum, zone, opening));

        Assert.EndsWith(label, step.Title);
    }

    [Fact]
    public void Unfinished_setup_resumes_from_the_same_place()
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
    public void Draft_lives_until_the_player_decides_its_fate()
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
