namespace Drums.Web;

/// <summary>Порядок совпадает с порядком отправки: сначала экран, потом его состояние.</summary>
public enum Slot { Hello, Screen, State, Position, Pong }

/// <summary>
/// Очередь одного устройства. Каждое сообщение описывает всё целиком, поэтому хранится только последнее
/// каждого вида: медленный телефон не копит очередь и не задерживает остальных.
/// </summary>
public sealed class WebClient
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _arrived = new(0, 1);
    private readonly byte[]?[] _waiting = new byte[]?[Enum.GetValues<Slot>().Length];

    public void Put(Slot slot, byte[] message)
    {
        lock (_gate)
        {
            if (slot is Slot.Screen)
            {
                // Состояние прежнего экрана к новому не относится.
                _waiting[(int)Slot.State] = _waiting[(int)Slot.Position] = null;
            }

            _waiting[(int)slot] = message;
            if (_arrived.CurrentCount == 0)
            {
                _arrived.Release();
            }
        }
    }

    public async Task<IReadOnlyList<byte[]>> TakeAsync(CancellationToken cancellation)
    {
        await _arrived.WaitAsync(cancellation);
        lock (_gate)
        {
            var batch = _waiting.OfType<byte[]>().ToList();
            Array.Clear(_waiting);
            return batch;
        }
    }
}
