namespace Drums.App;

/// <summary>
/// Находит разные выходы одной установки. Их имена отличаются окончанием:
/// «NUX DM-310 MIDI-IN», «NUX DM-310 MIDI-OUT», звуковой «NUX DM-310».
/// </summary>
public static class KitNames
{
    private const int Enough = 5;

    public static T? Closest<T>(IEnumerable<T> candidates, Func<T, string> name, string kit) where T : class =>
        candidates
            .Select(candidate => (candidate, Shared: SharedStart(name(candidate), kit)))
            .Where(match => match.Shared >= Enough)
            .OrderByDescending(match => match.Shared)
            .Select(match => match.candidate)
            .FirstOrDefault();

    private static int SharedStart(string one, string other) =>
        one.Zip(other).TakeWhile(pair => char.ToUpperInvariant(pair.First) == char.ToUpperInvariant(pair.Second)).Count();
}
