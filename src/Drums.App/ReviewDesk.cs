using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public enum ReviewField { Title, Part, Grid, Zones, FirstBar, Note }

/// <param name="Note">MIDI-нота, если строка назначает ей барабан.</param>
public sealed record ReviewRow(ReviewField Field, int? Note = null);

public enum ReviewKey { Up, Down, Less, More, Confirm, Switch, Erase, Leave }

public sealed record Editing;

/// <summary>Урок с таким именем уже есть. Ждём выбора: другое название или замена.</summary>
public sealed record AskReplace(string Path, string FreeTitle);

public sealed record DraftSaved(string Path, string LessonId);

public sealed record DraftDiscarded;

public union ReviewStage(Editing, AskReplace, DraftSaved, DraftDiscarded);

/// <param name="Lesson">Урок, каким он сохранится.</param>
/// <param name="FirstBar">С какого такта показаны ноты, с нуля.</param>
/// <param name="ShowsNotes">Показаны ноты, а не список настроек и потерь.</param>
public sealed record ReviewState(
    LessonDraft Draft, Lesson Lesson, ImmutableList<DraftLoss> Losses, ImmutableList<ReviewRow> Rows, ReviewRow Selected,
    int FirstBar, bool ShowsNotes, ReviewStage Stage, string? Problem);

/// <summary>Просмотр записи или импорта перед сохранением, без отрисовки.</summary>
public sealed class ReviewDesk
{
    private const int MaxTitle = 60;

    // Нет - ноту пропустить.
    private static readonly ImmutableList<Pad?> Pads =
    [
        null, new(Drum.Kick), new(Drum.Snare), new(Drum.Snare, Zone.Rim), new(Drum.Tom1), new(Drum.Tom2), new(Drum.FloorTom),
        new(Drum.HiHat, Zone.Main, Opening.Closed), new(Drum.HiHat, Zone.Main, Opening.Open), new(Drum.HiHatPedal),
        new(Drum.Crash), new(Drum.Crash2), new(Drum.Ride),
    ];

    private readonly ILessonLibrary _library;

    public ReviewDesk(ILessonLibrary library, Take take)
    {
        _library = library;
        var draft = LessonDraft.Of(take);
        var (lesson, losses) = draft.Build();
        var rows = RowsOf(draft);

        // Записанное хочется сразу увидеть, а у файла важнее, что из него потеряно.
        State = new ReviewState(draft, lesson, losses, rows, rows[0], 0, ShowsNotes: take.IsRecorded, new Editing(), null);
    }

    public ReviewState State { get; private set; }

    public void Press(ReviewKey key)
    {
        State = State with { Problem = null };
        switch (State.Stage)
        {
            case AskReplace ask:
                Answer(ask, key);
                break;
            case Editing:
                Edit(key);
                break;
        }
    }

    /// <summary>Дописывает букву к названию, если выбрана его строка.</summary>
    public void Type(char letter)
    {
        if (State is { Stage: Editing, Selected.Field: ReviewField.Title } && State.Draft.Title.Length < MaxTitle)
        {
            Apply(State.Draft with { Title = State.Draft.Title + letter });
        }
    }

    private void Edit(ReviewKey key)
    {
        switch (key)
        {
            case ReviewKey.Up or ReviewKey.Down:
                State = State with { Selected = Step(State.Rows, State.Selected, key is ReviewKey.Down ? 1 : -1) };
                break;
            case ReviewKey.Less or ReviewKey.More:
                Change(key is ReviewKey.More ? 1 : -1);
                break;
            case ReviewKey.Switch:
                State = State with { ShowsNotes = !State.ShowsNotes };
                break;
            case ReviewKey.Erase when State is { Selected.Field: ReviewField.Title, Draft.Title: { Length: > 0 } title }:
                Apply(State.Draft with { Title = title[..^1] });
                break;
            case ReviewKey.Leave:
                State = State with { Stage = new DraftDiscarded() };
                break;
            case ReviewKey.Confirm:
                Save(replace: false);
                break;
        }
    }

    private void Answer(AskReplace ask, ReviewKey key)
    {
        switch (key)
        {
            case ReviewKey.Confirm:
                Apply(State.Draft with { Title = ask.FreeTitle });
                Save(replace: false);
                break;
            case ReviewKey.Switch:
                Save(replace: true);
                break;
            case ReviewKey.Leave:
                State = State with { Stage = new Editing() };
                break;
        }
    }

    private void Change(int by)
    {
        var draft = State.Draft;
        switch (State.Selected)
        {
            case { Field: ReviewField.Part }:
                Apply(draft with { Part = Math.Clamp(draft.Part + by, 0, draft.Take.Parts.Count - 1) });
                break;
            case { Field: ReviewField.Grid }:
                var grids = LessonDraft.GridsFor(draft.Take.Time).Select(grid => (Grid?)grid);
                Apply(draft with { Grid = Step([.. draft.Take.IsRecorded ? grids : grids.Prepend(null)], draft.Grid, by) });
                break;
            case { Field: ReviewField.Zones }:
                Apply(draft with { KeepsZones = !draft.KeepsZones });
                break;
            case { Field: ReviewField.FirstBar }:
                State = State with { FirstBar = Math.Clamp(State.FirstBar + by, 0, State.Lesson.Bars.Count - 1) };
                break;
            case { Note: { } note }:
                var next = Step(Pads, draft.Map.Pads.GetValueOrDefault(note), by);
                Apply(draft with { Map = draft.Map with { Pads = next is null ? draft.Map.Pads.Remove(note) : draft.Map.Pads.SetItem(note, next) } });
                break;
        }
    }

    private void Apply(LessonDraft draft)
    {
        var (lesson, losses) = draft.Build();
        State = State with
        {
            Draft = draft, Lesson = lesson, Losses = losses, Rows = RowsOf(draft), FirstBar = Math.Min(State.FirstBar, lesson.Bars.Count - 1),
        };
    }

    private void Save(bool replace)
    {
        var lesson = State.Lesson;
        if (lesson.Title.Length == 0 || lesson.Bars.TrueForAll(bar => bar.Notes.IsEmpty))
        {
            State = State with { Stage = new Editing(), Problem = lesson.Title.Length == 0 ? "Введите название." : "В уроке нет ни одной ноты." };
            return;
        }

        State = _library.Save(lesson, replace) switch
        {
            LessonSaved saved => State with { Stage = new DraftSaved(saved.Path, lesson.Id) },
            NameTaken taken => State with { Stage = new AskReplace(taken.Path, taken.FreeTitle) },
            LessonNotSaved failed => State with { Stage = new Editing(), Problem = $"Не сохранено: {failed.Reason}" },
        };
    }

    private static ImmutableList<ReviewRow> RowsOf(LessonDraft draft)
    {
        var rows = ImmutableList.Create(new ReviewRow(ReviewField.Title));
        if (draft.Take.Parts.Count > 1)
        {
            rows = rows.Add(new ReviewRow(ReviewField.Part));
        }

        rows = rows.AddRange([new(ReviewField.Grid), new(ReviewField.Zones), new(ReviewField.FirstBar)]);

        // У записи раскладка известна из настройки установки.
        return draft.Take.IsRecorded ? rows : rows.AddRange(draft.Take.Parts[draft.Part].Notes
            .Select(note => note.Note).Distinct().Order().Select(note => new ReviewRow(ReviewField.Note, note)));
    }

    private static T Step<T>(ImmutableList<T> values, T current, int by) =>
        values[Math.Clamp(Math.Max(0, values.IndexOf(current)) + by, 0, values.Count - 1)];
}
