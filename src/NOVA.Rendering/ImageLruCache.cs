using System;
using System.Collections.Generic;

namespace Nova;

/// <summary>
/// O(1) memory-bounded LRU cache for decoded images and GIF frame sequences.
/// Evicts only the least recently used entries when exceeding MaxBytes (default 48 MiB).
/// </summary>
public sealed class ImageLruCache<T> where T : class
{
    private sealed class Node
    {
        public string Key;
        public T Value;
        public long Bytes;

        public Node(string key, T value, long bytes)
        {
            Key = key;
            Value = value;
            Bytes = bytes;
        }
    }

    private readonly object gate = new();
    private readonly Dictionary<string, LinkedListNode<Node>> map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Node> lru = new();

    public long MaxBytes { get; }
    public long TotalBytes { get; private set; }
    public long Hits { get; private set; }
    public long Misses { get; private set; }
    public int Count
    {
        get
        {
            lock (gate) return map.Count;
        }
    }

    public ImageLruCache(long maxBytes = 48L * 1024L * 1024L)
    {
        MaxBytes = Math.Max(64 * 1024, maxBytes);
    }

    public bool TryGet(string key, out T? value)
    {
        lock (gate)
        {
            if (map.TryGetValue(key, out LinkedListNode<Node>? node))
            {
                lru.Remove(node);
                lru.AddFirst(node);
                Hits++;
                value = node.Value.Value;
                return true;
            }
            Misses++;
            value = null;
            return false;
        }
    }

    public void Put(string key, T value, long bytes)
    {
        long size = Math.Max(1, bytes);
        lock (gate)
        {
            if (map.TryGetValue(key, out LinkedListNode<Node>? existing))
            {
                TotalBytes -= existing.Value.Bytes;
                existing.Value.Value = value;
                existing.Value.Bytes = size;
                TotalBytes += size;
                lru.Remove(existing);
                lru.AddFirst(existing);
            }
            else
            {
                LinkedListNode<Node> created = new(new Node(key, value, size));
                lru.AddFirst(created);
                map[key] = created;
                TotalBytes += size;
            }

            while (TotalBytes > MaxBytes && lru.Count > 1)
            {
                LinkedListNode<Node>? tail = lru.Last;
                if (tail == null) break;
                lru.RemoveLast();
                map.Remove(tail.Value.Key);
                TotalBytes -= tail.Value.Bytes;
            }
        }
    }

    public bool Remove(string key)
    {
        lock (gate)
        {
            if (map.TryGetValue(key, out LinkedListNode<Node>? node))
            {
                lru.Remove(node);
                map.Remove(key);
                TotalBytes -= node.Value.Bytes;
                return true;
            }
            return false;
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            map.Clear();
            lru.Clear();
            TotalBytes = 0;
        }
    }
}
