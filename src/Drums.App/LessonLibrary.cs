using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public sealed record ReadyLesson(string Path, Lesson Lesson);

public sealed record BrokenLesson(string Path, ImmutableList<LessonError> Errors);

public union LessonEntry(ReadyLesson, BrokenLesson);

public sealed record LessonSaved(string Path);

/// <param name="Path">Файл, который уже занимает это имя.</param>
/// <param name="FreeTitle">Похожее название, с которым имя свободно.</param>
public sealed record NameTaken(string Path, string FreeTitle);

public sealed record LessonNotSaved(string Reason);

public union LessonSaving(LessonSaved, NameTaken, LessonNotSaved);

public interface ILessonLibrary
{
    /// <summary>Перечитывает уроки. Стартовый набор появляется, только если папки уроков ещё нет.</summary>
    ImmutableList<LessonEntry> Load();

    /// <param name="replace">Заменить урок с тем же именем. Без этого существующий файл не меняется.</param>
    LessonSaving Save(Lesson lesson, bool replace);
}
