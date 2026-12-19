using System.Collections.Concurrent;
using ObservabilityPlatform.Domain.Sources;

namespace ObservabilityPlatform.Application.Identity.SourceKeys;

/// <summary>
/// Collects successful key uses in memory, so <c>last_used_at</c> is written at most once a minute per key
/// (<see cref="SourceApiKey.UseRecordInterval"/>) by a background flush instead of once per request. Memory stays
/// bounded by the number of keys. Thread-safe; registered as a singleton.
/// </summary>
public sealed class ApiKeyUsageTracker
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _pending = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _written = new();

    public void Record(Guid keyId, DateTimeOffset usedAt)
    {
        if (_written.TryGetValue(keyId, out var lastWritten) && usedAt - lastWritten < SourceApiKey.UseRecordInterval)
        {
            return;
        }

        _pending.AddOrUpdate(keyId, usedAt, (_, existing) => usedAt > existing ? usedAt : existing);
    }

    /// <summary>Takes the pending uses. The caller writes them and then calls <see cref="MarkWritten"/>.</summary>
    public IReadOnlyCollection<KeyValuePair<Guid, DateTimeOffset>> TakePending()
    {
        var taken = new List<KeyValuePair<Guid, DateTimeOffset>>();
        foreach (var keyId in _pending.Keys)
        {
            if (_pending.TryRemove(keyId, out var usedAt))
            {
                taken.Add(new KeyValuePair<Guid, DateTimeOffset>(keyId, usedAt));
            }
        }

        return taken;
    }

    public void MarkWritten(IEnumerable<KeyValuePair<Guid, DateTimeOffset>> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        foreach (var (keyId, usedAt) in written)
        {
            _written[keyId] = usedAt;
        }
    }

    /// <summary>Puts uses back after a failed write, so the next flush tries again.</summary>
    public void Restore(IEnumerable<KeyValuePair<Guid, DateTimeOffset>> unwritten)
    {
        ArgumentNullException.ThrowIfNull(unwritten);
        foreach (var (keyId, usedAt) in unwritten)
        {
            _pending.AddOrUpdate(keyId, usedAt, (_, existing) => usedAt > existing ? usedAt : existing);
        }
    }
}
