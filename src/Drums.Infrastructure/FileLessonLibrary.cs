using System.Collections.Immutable;
using Drums.App;
using Drums.Core;

namespace Drums.Infrastructure;

public sealed class FileLessonLibrary(string home) : ILessonLibrary
{
    private const string Pattern = "*.drum";
    private const string StarterPrefix = "starter/";

    private readonly string _lessons = Path.Combine(home, "lessons");
    private readonly string _generated = Path.Combine(home, "generated");

    public ImmutableList<LessonEntry> Load()
    {
        if (!Directory.Exists(_lessons))
        {
            CreateStarterSet();
        }

        var files = new[] { _lessons, _generated }
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, Pattern).Order(StringComparer.Ordinal));

        var owners = new Dictionary<string, string>();
        var entries = ImmutableList.CreateBuilder<LessonEntry>();
        foreach (var path in files)
        {
            var entry = Read(path);

            // История хранится по id, поэтому двум урокам нельзя делить один.
            if (entry is ReadyLesson { Lesson.Id: var id } && !owners.TryAdd(id, path))
            {
                entry = new BrokenLesson(path, [new LessonError(1, $"id «{id}» уже занят файлом {Path.GetFileName(owners[id])}, укажите другой")]);
            }

            entries.Add(entry);
        }

        return entries.ToImmutable();
    }

    public LessonSaving Save(Lesson lesson, bool replace)
    {
        // Чтение заодно создаёт стартовый набор: иначе новая папка с одним уроком отменила бы его.
        try
        {
            var owners = Load().Select(entry => entry is ReadyLesson ready ? ready : null).OfType<ReadyLesson>().ToDictionary(ready => ready.Lesson.Id, ready => ready.Path);
            if (!replace && Taken(lesson.Id) is { } taken)
            {
                var free = Enumerable.Range(2, int.MaxValue - 2).Select(number => $"{lesson.Title} {number}").First(title => Taken(LessonDraft.IdOf(title)) is null);
                return new NameTaken(taken, free);
            }

            var path = Taken(lesson.Id) ?? PathOf(lesson.Id);
            var draft = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(draft, LessonFormat.Write(lesson));
            File.Move(draft, path, overwrite: replace);
            return new LessonSaved(path);

            string? Taken(string id) => owners.TryGetValue(id, out var owner) ? owner : File.Exists(PathOf(id)) ? PathOf(id) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new LessonNotSaved(error.Message);
        }
    }

    private string PathOf(string id) => Path.Combine(_lessons, $"{id}.drum");

    private static LessonEntry Read(string path)
    {
        try
        {
            return LessonFormat.Parse(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path)) switch
            {
                ParsedLesson parsed => new ReadyLesson(path, parsed.Lesson),
                InvalidLesson invalid => new BrokenLesson(path, invalid.Errors),
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new BrokenLesson(path, [new LessonError(1, $"файл не читается: {error.Message}")]);
        }
    }

    private void CreateStarterSet()
    {
        // Папка появляется сразу целиком: прерванный первый запуск не оставит половину набора.
        Directory.CreateDirectory(home);
        var draft = Directory.CreateDirectory(Path.Combine(home, $"lessons.{Guid.NewGuid():N}.tmp")).FullName;
        var assembly = typeof(FileLessonLibrary).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(StarterPrefix, StringComparison.Ordinal)))
        {
            using var source = assembly.GetManifestResourceStream(name)!;
            using var target = File.Create(Path.Combine(draft, name[StarterPrefix.Length..]));
            source.CopyTo(target);
        }

        Directory.Move(draft, _lessons);
    }
}
