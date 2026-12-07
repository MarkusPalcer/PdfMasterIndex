using SimpleDateTimeProvider;

namespace PdfMasterIndex.Service.Application.Documents;

public sealed class DocumentCache : IDisposable
{
    private readonly Dictionary<Guid, LinkedListNode<Entry>> entries = new();
    private readonly LinkedList<Entry> recency = new();
    private readonly object sync = new();
    private readonly long maxBytes;
    private readonly TimeSpan expiration;
    private readonly IDateTimeProvider clock;
    private readonly Timer timer;
    private long size;

    public DocumentCache(TimeSpan expiration, long maxBytes, IDateTimeProvider clock)
    {
        if (expiration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(expiration));
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        this.expiration = expiration;
        this.maxBytes = maxBytes;
        this.clock = clock;
        var interval = TimeSpan.FromSeconds(Math.Min(expiration.TotalSeconds, 10));
        timer = new Timer(_ => { lock (sync) RemoveExpired(); }, null, interval, interval);
    }

    public CachedDocument? Get(Guid id)
    {
        lock (sync)
        {
            RemoveExpired();
            if (!entries.TryGetValue(id, out var node)) return null;
            node.Value.LastAccess = clock.UtcNow;
            recency.Remove(node);
            recency.AddLast(node);
            return node.Value.Document;
        }
    }

    public void Set(Guid id, CachedDocument document)
    {
        lock (sync)
        {
            RemoveExpired();
            if (entries.TryGetValue(id, out var old)) Remove(old);
            var node = recency.AddLast(new Entry(id, document, clock.UtcNow));
            entries.Add(id, node);
            size += document.Bytes.LongLength;
            while (size > maxBytes) Remove(recency.First!);
        }
    }

    private void RemoveExpired()
    {
        while (recency.First is { } node && clock.UtcNow - node.Value.LastAccess >= expiration)
            Remove(node);
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        size -= node.Value.Document.Bytes.LongLength;
        entries.Remove(node.Value.Id);
        recency.Remove(node);
    }

    public void Dispose() => timer.Dispose();

    private sealed class Entry(Guid id, CachedDocument document, DateTime lastAccess)
    {
        public Guid Id { get; } = id;
        public CachedDocument Document { get; } = document;
        public DateTime LastAccess { get; set; } = lastAccess;
    }
}

public sealed record CachedDocument(byte[] Bytes, string Name);