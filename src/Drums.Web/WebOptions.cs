namespace Drums.Web;

/// <param name="IsLocal">Слушать только этот компьютер.</param>
/// <param name="NewKey">Сменить ключ, прежние ссылки перестанут работать.</param>
public sealed record WebOptions(int Port = WebOptions.DefaultPort, bool IsLocal = false, bool NewKey = false)
{
    public const int DefaultPort = 5080;
}

/// <param name="Problem">Нет, если справку попросили.</param>
public sealed record WebHelp(string? Problem)
{
    public const string Text = """
        drums-web                 открыть тренажёр в браузере
          --port <номер>          другой порт, обычно 5080
          --local                 только на этом компьютере
          --new-key               сменить ключ в ссылке
        """;
}

public union WebArguments(WebOptions, WebHelp)
{
    public static WebArguments Parse(IReadOnlyList<string> args)
    {
        var options = new WebOptions();
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--local":
                    options = options with { IsLocal = true };
                    break;
                case "--new-key":
                    options = options with { NewKey = true };
                    break;
                case "--port" when i + 1 < args.Count && int.TryParse(args[i + 1], out var port) && port is > 0 and <= 65535:
                    options = options with { Port = port };
                    i++;
                    break;
                case "--port":
                    return new WebHelp("Для --port нужен номер от 1 до 65535");
                case "help" or "--help" or "-h":
                    return new WebHelp(null);
                default:
                    return new WebHelp($"Неизвестный параметр: {args[i]}");
            }
        }

        return options;
    }
}
