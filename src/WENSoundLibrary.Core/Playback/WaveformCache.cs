namespace WENSoundLibrary.Core.Playback;

/// <summary>波形缓存键：文件变化（大小/mtime）或目标宽度变化即失效。</summary>
internal sealed record WaveformKey(string Path, long FileSize, DateTime MtimeUtc, int Width);

/// <summary>
/// 峰值小容量 LRU 缓存（默认 ≤32 条）。命中即整条返回同一实例，不再产生磁盘读取。
/// </summary>
internal sealed class WaveformCache
{
    private readonly int _capacity;
    private readonly LinkedList<KeyValuePair<WaveformKey, WaveformData>> _lru = new();
    private readonly Dictionary<WaveformKey, LinkedListNode<KeyValuePair<WaveformKey, WaveformData>>> _index = new();
    private readonly object _gate = new();

    public WaveformCache(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public int Count
    {
        get { lock (_gate) { return _lru.Count; } }
    }

    public WaveformData? Get(WaveformKey key)
    {
        lock (_gate)
        {
            if (!_index.TryGetValue(key, out var node)) return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Value;
        }
    }

    public void Add(WaveformKey key, WaveformData data)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var existing))
            {
                // 键命中但值需更新（尺寸不变则通常不会发生）：换值并刷新 LRU 顺序。
                _lru.Remove(existing);
                _index.Remove(key);
            }
            var node = _lru.AddFirst(new KeyValuePair<WaveformKey, WaveformData>(key, data));
            _index[key] = node;
            while (_lru.Count > _capacity)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _index.Remove(last.Value.Key);
            }
        }
    }
}
