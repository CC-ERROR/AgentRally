namespace AgentRally.Markdown;

/// <summary>
/// Bounded LRU cache for parsed <see cref="MdDocument"/> instances, constrained by both entry count and memory budget.
/// </summary>
public sealed class MarkdownCache
{
    readonly record struct CacheKey(string Markdown, string ProjectRoot);
    sealed class Entry(CacheKey key, MdDocument document, long estimatedBytes)
    {
        public CacheKey Key { get; } = key;
        public MdDocument Document { get; } = document;
        public long EstimatedBytes { get; } = estimatedBytes;
    }

    readonly object gate = new();
    readonly Dictionary<CacheKey, LinkedListNode<Entry>> map = new();
    readonly LinkedList<Entry> lru = new();

    public int MaxEntries { get; }
    public long MaxEstimatedBytes { get; }

    public int Count { get { lock (gate) return map.Count; } }
    public long EstimatedBytes { get; private set; }
    public long Hits { get; private set; }
    public long Misses { get; private set; }

    public MarkdownCache(int maxEntries = 256, long maxEstimatedBytes = 8L * 1024 * 1024)
    {
        if (maxEntries <= 0) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxEstimatedBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxEstimatedBytes));
        MaxEntries = maxEntries;
        MaxEstimatedBytes = maxEstimatedBytes;
    }

    static string NormalizeRoot(string? projectRoot) =>
        string.IsNullOrWhiteSpace(projectRoot) ? "" : projectRoot.Trim();

    static long EstimateSize(string markdown, MdDocument document)
    {
        // UTF-16 string storage plus AST node overhead.
        long baseBytes = Math.Max(256L, markdown.Length * 4L + 256L);
        long blockOverhead = document.Blocks.Count * 128L;
        return baseBytes + blockOverhead;
    }

    public MdDocument GetOrParse(string? markdown, string? projectRoot = null, Func<string, MdDocument>? parser = null)
    {
        if (string.IsNullOrEmpty(markdown)) return new MdDocument([]);
        var key = new CacheKey(markdown, NormalizeRoot(projectRoot));

        lock (gate)
        {
            if (map.TryGetValue(key, out var existing))
            {
                lru.Remove(existing);
                lru.AddFirst(existing);
                Hits++;
                return existing.Value.Document;
            }
            Misses++;
        }

        var parsed = parser != null ? parser(markdown) : MarkdownReader.Parse(markdown, projectRoot);
        var bytes = EstimateSize(markdown, parsed);

        // Skip caching single oversized documents so one giant paste never flushes the whole cache.
        if (bytes > MaxEstimatedBytes / 2) return parsed;

        lock (gate)
        {
            if (map.TryGetValue(key, out var race))
            {
                lru.Remove(race);
                lru.AddFirst(race);
                return race.Value.Document;
            }

            var node = new LinkedListNode<Entry>(new Entry(key, parsed, bytes));
            lru.AddFirst(node);
            map[key] = node;
            EstimatedBytes += bytes;

            while (map.Count > MaxEntries || EstimatedBytes > MaxEstimatedBytes)
            {
                var tail = lru.Last;
                if (tail == null) break;
                lru.RemoveLast();
                map.Remove(tail.Value.Key);
                EstimatedBytes -= tail.Value.EstimatedBytes;
            }
        }

        return parsed;
    }

    public void Clear()
    {
        lock (gate)
        {
            map.Clear();
            lru.Clear();
            EstimatedBytes = 0;
        }
    }
}
