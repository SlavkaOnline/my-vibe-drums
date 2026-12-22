using System.Collections.Concurrent;
using Drums.Tui;

namespace Drums.IntegrationTests;

internal sealed class ScriptedKeyboard : IKeyboard
{
    private readonly ConcurrentQueue<ConsoleKey> _keys = new();

    public void Press(ConsoleKey key) => _keys.Enqueue(key);

    public ConsoleKey? TryRead() => _keys.TryDequeue(out var key) ? key : null;
}
