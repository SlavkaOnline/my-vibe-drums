namespace Drums.Tui;

public interface IKeyboard
{
    /// <summary>Нажатая клавиша или null, если ничего не нажато.</summary>
    ConsoleKeyInfo? TryRead();
}

public sealed class ConsoleKeyboard : IKeyboard
{
    public ConsoleKeyInfo? TryRead() =>
        !Console.IsInputRedirected && Console.KeyAvailable ? Console.ReadKey(intercept: true) : null;
}
