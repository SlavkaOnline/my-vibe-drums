using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Drums.Web;

/// <summary>Ключ из ссылки. Без него страница не получает данных и не управляет уроком.</summary>
public sealed record WebKey(string Value)
{
    private const int Bytes = 16;

    public static WebKey Create() => new(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Bytes)));

    public bool Matches(string? given) =>
        given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(Value));

    /// <summary>Читает ключ прошлого запуска, чтобы закладки продолжали работать. Нечитаемый файл заменяется новым ключом.</summary>
    public static WebKey LoadOrCreate(string home, bool renew)
    {
        var path = Path.Combine(home, "web.json");
        if (!renew && Load(path) is { } known)
        {
            return known;
        }

        var key = Create();
        Directory.CreateDirectory(home);
        var draft = path + ".tmp";
        File.Delete(draft);
        var access = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            access.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var file = new FileStream(draft, access))
        {
            JsonSerializer.Serialize(file, new KeyFile(key.Value), JsonSerializerOptions.Web);
        }

        File.Move(draft, path, overwrite: true);
        return key;
    }

    private static WebKey? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(path), JsonSerializerOptions.Web) is { Key: { Length: >= 2 * Bytes } key } ? new WebKey(key) : null;
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            return null;
        }
    }

    private sealed record KeyFile(string? Key);
}
