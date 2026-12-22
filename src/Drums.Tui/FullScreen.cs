using Spectre.Console;

namespace Drums.Tui;

/// <summary>
/// Отдельный экран на весь терминал. После закрытия возвращается то, что было в терминале до запуска.
/// Без поддержки управляющих последовательностей вывод идёт обычными строками.
/// </summary>
internal sealed class FullScreen(IAnsiConsole console)
{
    private const string Enter = "\e[?1049h";
    private const string Leave = "\e[?1049l";
    private const string ShowCursor = "\e[?25h";

    // Не Clear из Spectre.Console: он стирает и историю терминала.
    private const string Wipe = "\e[2J\e[H";

    private int _depth;

    public bool IsOpen => _depth > 0;

    /// <summary>Вложенный экран занимает место внешнего и ничего не закрывает.</summary>
    public IDisposable Open()
    {
        if (!console.Profile.Capabilities.Ansi)
        {
            return new Closing(() => { });
        }

        if (_depth++ == 0)
        {
            Console.CancelKeyPress += Restore;
            Send(Enter);
        }

        Send(Wipe);
        return new Closing(Close);
    }

    public void Clear()
    {
        if (IsOpen)
        {
            Send(Wipe);
        }
    }

    private void Close()
    {
        if (--_depth == 0)
        {
            Console.CancelKeyPress -= Restore;
            Send(Leave);
        }
    }

    // Ctrl+C завершает программу сразу, без закрытия экранов.
    private void Restore(object? sender, ConsoleCancelEventArgs args) => Send(Leave + ShowCursor);

    private void Send(string sequence)
    {
        console.Profile.Out.Writer.Write(sequence);
        console.Profile.Out.Writer.Flush();
    }

    private sealed class Closing(Action close) : IDisposable
    {
        private bool _isClosed;

        // Экран можно закрыть раньше конца using, чтобы сообщение осталось в терминале.
        public void Dispose()
        {
            if (!_isClosed)
            {
                _isClosed = true;
                close();
            }
        }
    }
}
