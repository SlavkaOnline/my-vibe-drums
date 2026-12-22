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
    public void Первый_запуск_создаёт_стартовый_набор_без_ошибок()
    {
        var entries = new FileLessonLibrary(_home).Load();

        Assert.True(entries.Count >= 10);
        Assert.All(entries, entry => Assert.Equal(new Starter(), Ready(entry).Lesson.Origin.Value));
        Assert.Equal(entries.Count, Directory.GetFiles(Lessons).Length);
    }

    [Fact]
    public void Правки_и_удаления_пользователя_сохраняются()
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
    public void Ошибочный_файл_не_мешает_остальным()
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
    public void Без_id_он_берётся_из_имени_файла()
    {
        Write("мой-бит.drum", Beat);

        Assert.Equal("мой-бит", Ready(Assert.Single(new FileLessonLibrary(_home).Load())).Lesson.Id);
    }

    [Fact]
    public void Одинаковый_id_у_двух_файлов_объясняется()
    {
        Write("a.drum", "id: beat\n" + Beat);
        Write("b.drum", "id: beat\n" + Beat);

        var entries = new FileLessonLibrary(_home).Load();

        Assert.Single(entries, entry => entry is ReadyLesson);
        var broken = (BrokenLesson)Assert.Single(entries, entry => entry is BrokenLesson).Value!;
        Assert.Contains("a.drum", Assert.Single(broken.Errors).Reason);
    }

    [Fact]
    public void Созданные_упражнения_видны_вместе_с_уроками()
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
