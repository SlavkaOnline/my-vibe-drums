using Drums.App;
using Drums.Core;
using Drums.Infrastructure;

namespace Drums.IntegrationTests;

public sealed class LessonLibraryTests : IDisposable
{
    private const string Beat = """
        title: Мой бит
        tempo: 90
        time: 4/4
        [1]
        SD | ---- x--- ---- x--- |
        """;

    private readonly string _home = Directory.CreateTempSubdirectory("drums-test-").FullName;

    private string Lessons => Path.Combine(_home, "lessons");

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void First_run_creates_starter_lessons_without_errors()
    {
        var entries = new FileLessonLibrary(_home).Load();

        Assert.True(entries.Count >= 10);
        Assert.All(entries, entry => Assert.Equal(new Starter(), Ready(entry).Lesson.Origin.Value));
        Assert.Equal(entries.Count, Directory.GetFiles(Lessons).Length);
    }

    [Theory]
    [InlineData("13-sync-snare-kick", Drum.Snare, Drum.Kick)]
    [InlineData("14-sync-hat-kick", Drum.HiHat, Drum.Kick)]
    [InlineData("15-sync-hat-snare-kick", Drum.HiHat, Drum.Snare, Drum.Kick)]
    [InlineData("16-sync-mix", Drum.HiHat, Drum.Snare, Drum.Kick)]
    public void Starter_set_trains_hands_and_foot_together(string id, params Drum[] drums)
    {
        var lesson = new FileLessonLibrary(_home).Load().Select(entry => Ready(entry).Lesson).Single(lesson => lesson.Id == id);

        Assert.Contains(lesson.Bars, bar => bar.Notes.GroupBy(note => note.Tick).Any(beat => drums.All(drum => beat.Any(note => note.Pad.Drum == drum))));
    }

    [Fact]
    public void Saved_lesson_replaces_another_only_when_asked()
    {
        var library = new FileLessonLibrary(_home);
        var starter = Ready(library.Load()[0]);
        var changed = starter.Lesson with { Tempo = 99, Origin = new Own() };

        Assert.Equal(new NameTaken(starter.Path, $"{changed.Title} 2"), library.Save(changed, replace: false).Value);
        Assert.Equal(starter.Lesson.Tempo, Ready(library.Load()[0]).Lesson.Tempo);

        Assert.Equal(new LessonSaved(starter.Path), library.Save(changed, replace: true).Value);
        Assert.Equal(99, Ready(library.Load()[0]).Lesson.Tempo);
    }

    [Fact]
    public void First_saved_lesson_does_not_cancel_the_starter_set()
    {
        var lesson = Assert.IsType<ParsedLesson>(LessonFormat.Parse(Beat, "мой").Value).Lesson with { Id = "мой" };

        Assert.IsType<LessonSaved>(new FileLessonLibrary(_home).Save(lesson, replace: false).Value);
        Assert.True(new FileLessonLibrary(_home).Load().Count > 10);
    }

    [Fact]
    public void User_edits_and_deletions_are_kept()
    {
        var first = new FileLessonLibrary(_home).Load();
        var edited = Ready(first[0]).Path;
        var deleted = Ready(first[1]).Path;
        File.WriteAllText(edited, Beat);
        File.Delete(deleted);

        var second = new FileLessonLibrary(_home).Load();

        Assert.Equal(first.Count - 1, second.Count);
        Assert.Equal(Beat, File.ReadAllText(edited));
        Assert.False(File.Exists(deleted));
    }

    [Fact]
    public void Broken_file_does_not_affect_the_others()
    {
        Write("bad.drum", Beat.Replace("| ---- x--- ---- x--- |", "| ---- x--- |"));
        Write("good.drum", Beat);

        var entries = new FileLessonLibrary(_home).Load();

        var broken = Assert.Single(entries, entry => entry is BrokenLesson).Value as BrokenLesson;
        Assert.EndsWith("bad.drum", broken!.Path);
        Assert.Equal(5, Assert.Single(broken.Errors).Line);
        Assert.Equal("Мой бит", Ready(Assert.Single(entries, entry => entry is ReadyLesson)).Lesson.Title);
    }

    [Fact]
    public void Missing_id_is_taken_from_the_file_name()
    {
        Write("мой-бит.drum", Beat);

        Assert.Equal("мой-бит", Ready(Assert.Single(new FileLessonLibrary(_home).Load())).Lesson.Id);
    }

    [Fact]
    public void Duplicate_id_is_explained()
    {
        Write("a.drum", "id: beat\n" + Beat);
        Write("b.drum", "id: beat\n" + Beat);

        var entries = new FileLessonLibrary(_home).Load();

        Assert.Single(entries, entry => entry is ReadyLesson);
        var broken = (BrokenLesson)Assert.Single(entries, entry => entry is BrokenLesson).Value!;
        Assert.Contains("a.drum", Assert.Single(broken.Errors).Reason);
    }

    [Fact]
    public void Generated_exercises_are_listed_with_lessons()
    {
        Write("a.drum", Beat);
        Directory.CreateDirectory(Path.Combine(_home, "generated"));
        File.WriteAllText(Path.Combine(_home, "generated", "g.drum"), Beat);

        Assert.Equal(["a", "g"], new FileLessonLibrary(_home).Load().Select(entry => Ready(entry).Lesson.Id));
    }

    private void Write(string name, string text)
    {
        Directory.CreateDirectory(Lessons);
        File.WriteAllText(Path.Combine(Lessons, name), text);
    }

    private static ReadyLesson Ready(LessonEntry entry) => Assert.IsType<ReadyLesson>(entry.Value);
}
