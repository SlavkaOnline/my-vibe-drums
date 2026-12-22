using System.Text.RegularExpressions;

namespace Drums.Tui;

/// <summary>Путь в том виде, в каком терминал вставляет перетащенный файл.</summary>
public static partial class PastedPath
{
    public static string Clean(string text)
    {
        var path = text.Trim();
        if (path is ['\'' or '"', .. var inside, _] && path[0] == path[^1])
        {
            path = inside;
        }
        else if (!OperatingSystem.IsWindows())
        {
            path = Escaped().Replace(path, "$1");
        }

        return path.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..])
            : path;
    }

    [GeneratedRegex(@"\\(.)")]
    private static partial Regex Escaped();
}
