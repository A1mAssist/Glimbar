using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Security;

public sealed class WindowHandleRecency
{
	private const int _maxHistoryCount = 256;

	private readonly List<nint> _recentHandles = new List<nint>();

	public void Remember(nint handle)
	{
		if (handle != 0 && (_recentHandles.Count <= 0 || _recentHandles[0] != handle))
		{
			_recentHandles.Remove(handle);
			_recentHandles.Insert(0, handle);
			if (_recentHandles.Count > 256)
			{
				_recentHandles.RemoveAt(_recentHandles.Count - 1);
			}
		}
	}

	public IReadOnlyList<nint> OrderByRecency(IReadOnlyList<nint> handles)
	{
		HashSet<nint> availableHandles = handles.ToHashSet();
		HashSet<nint> seenHandles = _recentHandles.ToHashSet();
		List<nint> orderedHandles = new List<nint>();
		orderedHandles.AddRange(_recentHandles.Where(availableHandles.Contains));
		orderedHandles.AddRange(handles.Where((nint handle) => !seenHandles.Contains(handle)));
		return orderedHandles.AsReadOnly();
	}

}
