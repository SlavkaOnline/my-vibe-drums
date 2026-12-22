namespace Drums.Tui;

public interface IKeyboard
{
    /// <summary>Нажатая клавиша или null, если ничего не нажато.</summary>
    ConsoleKey? TryRead();
}

public sealed class ConsoleKeyboard : IKeyboard
{
    public ConsoleKey? TryRead() =>
        !Console.IsInputRedirected && Console.KeyAvailable ? Console.ReadKey(intercept: true).Key : null;
}
