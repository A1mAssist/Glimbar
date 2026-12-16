using System.Collections.Generic;

namespace Glimbar.Rendering;

internal sealed class LruCacheIndex<TKey>
	where TKey : notnull
{
	private readonly Dictionary<TKey, LinkedListNode<TKey>> _nodes = new();
	private readonly LinkedList<TKey> _order = new();

	public void Touch(TKey key)
	{
		if (_nodes.TryGetValue(key, out LinkedListNode<TKey>? node) && node != _order.First)
		{
			_order.Remove(node);
			_order.AddFirst(node);
		}
	}

	public void Add(TKey key)
	{
		if (_nodes.TryGetValue(key, out LinkedListNode<TKey>? node))
		{
			if (node != _order.First)
			{
				_order.Remove(node);
				_order.AddFirst(node);
			}
			return;
		}
		_nodes.Add(key, _order.AddFirst(key));
	}

	public bool EvictOldestIfOver(int capacity, out TKey key)
	{
		if (_nodes.Count <= capacity)
		{
			key = default!;
			return false;
		}
		LinkedListNode<TKey> node = _order.Last!;
		_order.RemoveLast();
		_nodes.Remove(node.Value);
		key = node.Value;
		return true;
	}

	public void ResetIfStale(int liveCount)
	{
		// Font reload clears the shared dictionaries directly; rebuild the order index on the next insert.
		if (_nodes.Count > liveCount)
		{
			_nodes.Clear();
			_order.Clear();
		}
	}

	public void Clear()
	{
		_nodes.Clear();
		_order.Clear();
	}
}
