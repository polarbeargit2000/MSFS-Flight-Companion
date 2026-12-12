namespace FlightCompanion.RemoteGateway;

public sealed class RateLimiter(int maxRequests, TimeSpan window)
{
    private readonly Queue<DateTime> _hits = new();
    private readonly object _lock = new();

    public bool TryAcquire()
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            while (_hits.Count > 0 && now - _hits.Peek() > window) _hits.Dequeue();
            if (_hits.Count >= maxRequests) return false;
            _hits.Enqueue(now);
            return true;
        }
    }
}
