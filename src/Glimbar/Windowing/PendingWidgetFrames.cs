using System;
using System.Collections.Generic;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

// The renderer publishes frames on the main thread. WPF consumes the latest one for each tile.
internal sealed class PendingWidgetFrames
{
	private readonly object _gate = new();
	private Dictionary<string, TilePicture> _pending = new(StringComparer.Ordinal);

	// Only the first frame in a batch needs to schedule a dispatcher callback.
	public bool Publish(string tile, TilePicture picture)
	{
		lock (_gate)
		{
			bool schedule = _pending.Count == 0;
			if (_pending.TryGetValue(tile, out var previous) && !ReferenceEquals(previous, picture))
				previous.Dispose();
			_pending[tile] = picture;
			return schedule;
		}
	}

	public void Flush(Action<string, TilePicture> display)
	{
		Dictionary<string, TilePicture> batch;
		lock (_gate)
		{
			batch = _pending;
			_pending = new(StringComparer.Ordinal);
		}
		try
		{
			foreach (var (tile, frame) in batch) display(tile, frame);
		}
		finally
		{
			foreach (var frame in batch.Values) frame.Dispose();
		}
	}
}
