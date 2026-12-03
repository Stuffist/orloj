namespace Olomoc.Server.Hosting;

/// <summary>
/// One lock per key, from a fixed set: keys sharing a stripe only wait for each other, and memory
/// does not grow with the number of keys seen (codes typed by anyone). Not reentrant.
/// </summary>
public sealed class StripedLocks(int stripes = 64)
{
    private readonly SemaphoreSlim[] _gates = Enumerable.Range(0, stripes).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>Waits for the key's lock; released when the result is disposed.</summary>
    public async Task<Releaser> LockAsync(string key)
    {
        var gate = _gates[(uint)StringComparer.Ordinal.GetHashCode(key) % (uint)_gates.Length];
        await gate.WaitAsync();
        return new Releaser(gate);
    }

    public readonly struct Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
