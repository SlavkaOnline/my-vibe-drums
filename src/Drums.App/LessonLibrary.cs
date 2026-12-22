using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public sealed record ReadyLesson(string Path, Lesson Lesson);

public sealed record BrokenLesson(string Path, ImmutableList<LessonError> Errors);

public union LessonEntry(ReadyLesson, BrokenLesson);

public interface ILessonLibrary
{
    /// <summary>Перечитывает уроки. Стартовый набор появляется, только если папки уроков ещё нет.</summary>
    ImmutableList<LessonEntry> Load();
}
