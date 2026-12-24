using System.Collections.Concurrent;

namespace Hopparr.Server;

/// <summary>Lets only one at a time work on the thing with a key. Whoever holds it gives it back with Dispose.</summary>
public sealed class KeyedLock<TKey> where TKey : notnull
{
    /// <summary>One per key that was ever used.</summary>
    private readonly ConcurrentDictionary<TKey, SemaphoreSlim> gates = [];

    /// <returns>Null when someone else holds it.</returns>
    public IDisposable? TryEnter(TKey key)
    {
        var gate = GateOf(key);
        return gate.Wait(0) ? new Holder(gate) : null;
    }

    /// <summary>Waits until nobody else holds it.</summary>
    public async Task<IDisposable> EnterAsync(TKey key, CancellationToken ct)
    {
        var gate = GateOf(key);
        await gate.WaitAsync(ct);
        return new Holder(gate);
    }

    private SemaphoreSlim GateOf(TKey key) => gates.GetOrAdd(key, _ => new SemaphoreSlim(1));

    private sealed class Holder(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
