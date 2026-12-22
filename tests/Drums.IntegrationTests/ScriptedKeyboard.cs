using System.Collections.Concurrent;
using Drums.Tui;

namespace Drums.IntegrationTests;

internal sealed class ScriptedKeyboard : IKeyboard
{
    private readonly ConcurrentQueue<ConsoleKeyInfo> _keys = new();

    public void Press(ConsoleKey key, bool shift = false) => _keys.Enqueue(new ConsoleKeyInfo('\0', key, shift, alt: false, control: false));

    public void Type(char symbol) => _keys.Enqueue(new ConsoleKeyInfo(symbol, ConsoleKey.None, shift: false, alt: false, control: false));

    public ConsoleKeyInfo? TryRead() => _keys.TryDequeue(out var key) ? key : null;
}
