using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public sealed record SetupStep(Pad Pad, string Title, string Hint);

/// <summary>Слушаем выбранную зону.</summary>
/// <param name="WalkThrough">После подтверждения перейти к следующей зоне, а не к списку.</param>
public sealed record Listening(MonitorState Heard, bool WalkThrough);

/// <summary>Нота занята другой зоной, ждём решения игрока.</summary>
public sealed record ConfirmReplace(ImmutableList<int> Notes, Pad Owner, Listening Before);

/// <summary>Список зон и проверка: любой удар показывает, что распознано.</summary>
public sealed record Reviewing;

public sealed record AskSave;

/// <summary>Осталась незаконченная настройка, ждём решения, продолжать ли её.</summary>
public sealed record AskResume(SetupDraft Draft);

/// <param name="Draft">Незаконченная настройка, к которой игрок решил вернуться позже.</param>
public sealed record SetupClosed(bool Save, SetupDraft? Draft = null);

public union SetupStage(Listening, ConfirmReplace, Reviewing, AskSave, AskResume, SetupClosed);

public sealed record Silence;

/// <param name="Notes">Услышанные ноты, самая частая первой.</param>
public sealed record HeardNotes(ImmutableList<NoteSummary> Notes);

public union SetupReading(Silence, HeardNotes);

public enum SetupKey { Confirm, ConfirmAll, Replay, Clear, Next, Previous, Leave }

/// <param name="At">Зона, на которой остановились.</param>
public sealed record SetupDraft(DrumKit Kit, Pad At);

/// <summary>Настройка установки. Зона меняется только после подтверждения игрока.</summary>
public sealed record KitSetup(
    DrumKit Original,
    DrumKit Kit,
    int Selected,
    SetupStage Stage,
    Recognition? LastHit,
    HitFilter Filter,
    int Filtered,
    bool IsConnected)
{
    /// <summary>В скобках названия зон, как на экране модуля.</summary>
    public static ImmutableList<SetupStep> Steps { get; } =
    [
        new SetupStep(new(Drum.Kick), "Бочка", "ударьте педалью"),
        new SetupStep(new(Drum.Snare), "Малый, центр", "ударьте в центр"),
        new SetupStep(new(Drum.Snare, Zone.Rim), "Малый, обод", "ударьте по ободу"),
        new SetupStep(new(Drum.Tom1), "Том 1, центр", "ударьте в центр"),
        new SetupStep(new(Drum.Tom1, Zone.Rim), "Том 1, обод", "ударьте по ободу"),
        new SetupStep(new(Drum.Tom2), "Том 2, центр", "ударьте в центр"),
        new SetupStep(new(Drum.Tom2, Zone.Rim), "Том 2, обод", "ударьте по ободу"),
        new SetupStep(new(Drum.FloorTom), "Том 3 (напольный), центр", "ударьте в центр"),
        new SetupStep(new(Drum.FloorTom, Zone.Rim), "Том 3 (напольный), обод", "ударьте по ободу"),
        new SetupStep(new(Drum.HiHatPedal), "Хай-хэт педалью (pedal)", "нажмите педаль без палочек"),
        new SetupStep(new(Drum.HiHat, Zone.Main, Opening.Closed), "Хай-хэт закрытый (bow)", "нажмите педаль и, не отпуская, ударьте по поверхности"),
        new SetupStep(new(Drum.HiHat, Zone.Edge, Opening.Closed), "Хай-хэт закрытый, край (edge)", "нажмите педаль и, не отпуская, ударьте по краю"),
        new SetupStep(new(Drum.HiHat, Zone.Main, Opening.Open), "Хай-хэт открытый (bow)", "уберите ногу с педали и ударьте по поверхности"),
        new SetupStep(new(Drum.HiHat, Zone.Edge, Opening.Open), "Хай-хэт открытый, край (edge)", "уберите ногу с педали и ударьте по краю"),
        new SetupStep(new(Drum.Crash), "Крэш 1 (bow)", "ударьте по поверхности"),
        new SetupStep(new(Drum.Crash, Zone.Edge), "Крэш 1, край (edge)", "ударьте по краю"),
        new SetupStep(new(Drum.Crash2), "Крэш 2 (bow)", "ударьте по поверхности второго крэша"),
        new SetupStep(new(Drum.Crash2, Zone.Edge), "Крэш 2, край (edge)", "ударьте по краю второго крэша"),
        new SetupStep(new(Drum.Ride), "Райд (bow)", "ударьте по поверхности"),
        new SetupStep(new(Drum.Ride, Zone.Edge), "Райд, край (edge)", "ударьте по краю"),
    ];

    private static Listening FreshWalk { get; } = new(MonitorState.Empty, WalkThrough: true);

    /// <summary>Пустая установка настраивается подряд, настроенная открывается списком.</summary>
    public static KitSetup Start(DrumKit kit, FilterSettings? filter = null, SetupDraft? draft = null) =>
        new(kit, kit, 0, draft is not null ? new AskResume(draft) : FirstStage(kit), null, HitFilter.Start(filter ?? FilterSettings.Default), 0, IsConnected: true);

    private static SetupStage FirstStage(DrumKit kit) => kit.IsEmpty ? FreshWalk : new Reviewing();

    /// <summary>Что сохранить, чтобы продолжить после внезапного закрытия.</summary>
    public SetupDraft? Draft => Stage switch
    {
        AskResume ask => ask.Draft,
        SetupClosed closed => closed.Draft,
        _ => HasChanges ? new SetupDraft(Kit, Step.Pad) : null,
    };

    public SetupStep Step => Steps[Selected];

    public SetupReading Reading => Stage is Listening listening ? Read(listening.Heard) : new Silence();

    /// <summary>Услышана нота, которую модули обычно передают при другом положении педали.</summary>
    public bool IsPedalDoubtful => Step.Pad.Drum is Drum.HiHat && Reading is HeardNotes { Notes: [var top, ..] }
        && (Step.Pad.Opening is Opening.Closed ? top.Note is 46 or 26 : top.Note is 42 or 22);

    public KitSetup Apply(DrumSignal signal)
    {
        var next = signal switch
        {
            NoteStruck hit when Stage is Reviewing => Check(hit),
            DeviceLost => this with { IsConnected = false },
            NoteStruck or ControlMoved or PadPressed or OtherMidi => this,
        };

        return Stage is Listening listening
            ? next with { Stage = listening with { Heard = listening.Heard.Apply(signal) } }
            : next;
    }

    private KitSetup Check(NoteStruck hit)
    {
        var recognized = Kit.Recognize(hit.Note);
        var (filter, verdict) = Filter.Check(hit, recognized);
        return verdict switch
        {
            HitPassed => this with { Filter = filter, LastHit = recognized },
            HitTooQuiet or HitRepeated => this with { Filter = filter, Filtered = Filtered + 1 },
        };
    }

    public KitSetup Press(SetupKey key) => Stage switch
    {
        Listening listening => WhileListening(listening, key),
        ConfirmReplace replace => key switch
        {
            SetupKey.Confirm => Accept(replace.Notes, replace.Before),
            SetupKey.Replay or SetupKey.Leave => Listen(replace.Before.WalkThrough),
            SetupKey.Next or SetupKey.Previous => WhileListening(replace.Before, key),
            _ => this,
        },
        Reviewing => WhileReviewing(key),
        AskSave => key switch
        {
            SetupKey.Confirm => this with { Stage = new SetupClosed(Save: true) },
            SetupKey.Clear => this with { Stage = new SetupClosed(Save: false) },
            SetupKey.Leave => this with { Stage = new Reviewing() },
            _ => this,
        },
        AskResume ask => key switch
        {
            SetupKey.Confirm => this with
            {
                Kit = ask.Draft.Kit,
                Selected = Math.Max(0, Steps.FindIndex(step => step.Pad == ask.Draft.At)),
                Stage = FirstStage(Original),
            },
            SetupKey.Clear => this with { Stage = FirstStage(Original) },
            SetupKey.Leave => this with { Stage = new SetupClosed(Save: false, ask.Draft) },
            _ => this,
        },
        SetupClosed => this,
    };

    private KitSetup WhileListening(Listening listening, SetupKey key) => key switch
    {
        SetupKey.Confirm => Confirm(listening, all: false),
        SetupKey.ConfirmAll => Confirm(listening, all: true),
        SetupKey.Replay => Listen(listening.WalkThrough),
        SetupKey.Clear => ClearSelected().Advance(listening),
        SetupKey.Next => Advance(listening),
        SetupKey.Previous => (this with { Selected = Math.Max(0, Selected - 1) }).Listen(listening.WalkThrough),
        SetupKey.Leave => this with { Stage = new Reviewing(), LastHit = null },
        _ => this,
    };

    private KitSetup WhileReviewing(SetupKey key) => key switch
    {
        SetupKey.Confirm => Listen(walkThrough: false),
        SetupKey.Clear => ClearSelected(),
        SetupKey.Next => this with { Selected = Math.Min(Steps.Count - 1, Selected + 1) },
        SetupKey.Previous => this with { Selected = Math.Max(0, Selected - 1) },
        SetupKey.Leave => this with { Stage = HasChanges ? new AskSave() : new SetupClosed(Save: false) },
        _ => this,
    };

    private bool HasChanges => !Kit.Pads.SequenceEqual(Original.Pads);

    private KitSetup Confirm(Listening listening, bool all)
    {
        if (Reading is not HeardNotes heard)
        {
            return this;
        }

        ImmutableList<int> notes = [.. heard.Notes.Take(all ? heard.Notes.Count : 1).Select(n => n.Note)];
        var owner = notes.Select(note => Kit.OwnerOtherThan(Step.Pad, note)).FirstOrDefault(pad => pad is not null);
        return owner is null
            ? Accept(notes, listening)
            : this with { Stage = new ConfirmReplace(notes, owner, listening) };
    }

    private KitSetup Accept(ImmutableList<int> notes, Listening listening) =>
        (this with { Kit = Kit.Assign(Step.Pad, notes) }).Advance(listening);

    private KitSetup ClearSelected() => this with { Kit = Kit.Clear(Step.Pad) };

    private KitSetup Advance(Listening listening) =>
        listening.WalkThrough && Selected < Steps.Count - 1
            ? (this with { Selected = Selected + 1 }).Listen(walkThrough: true)
            : this with { Stage = new Reviewing(), LastHit = null };

    private KitSetup Listen(bool walkThrough) => this with { Stage = FreshWalk with { WalkThrough = walkThrough } };

    private static SetupReading Read(MonitorState heard) => heard.Notes.IsEmpty
        ? new Silence()
        : new HeardNotes([.. heard.Notes.Values.OrderByDescending(note => note.Hits)]);
}
