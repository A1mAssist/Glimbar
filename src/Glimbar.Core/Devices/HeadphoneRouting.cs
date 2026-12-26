using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Devices;

// Windows EndpointFormFactor values for render endpoints. A Bluetooth speaker is not a headset.
public readonly record struct PlaybackEndpoint(string Id, int FormFactor, Guid Container = default)
{
	public const int Headphones = 3;
	public const int Headset = 5;
	public bool IsHeadphone => FormFactor is Headphones or Headset;
}

public sealed class HeadphoneRouting
{
	private Dictionary<string, PlaybackEndpoint>? _active;
	private string? _lastDefault;
	private int _manualSelection;
	private readonly List<string> _route = [];

	// The first snapshot is a baseline, not a series of plug-ins. All calls run on the sound thread.
	public void Observe(IReadOnlyList<PlaybackEndpoint> outputs, string? current, int manualSelection,
		Func<string, bool> switchOutput, bool resuming = false)
	{
		var active = outputs.ToDictionary(output => output.Id, StringComparer.OrdinalIgnoreCase);
		// Endpoint enumeration and reading the default are separate calls into Windows.
		if (current != null && !active.ContainsKey(current) && _active?.ContainsKey(current) != true) return;
		var previous = _active;
		_active = active;
		string? before = _lastDefault;
		_lastDefault = current;
		bool picked = manualSelection != _manualSelection;
		_manualSelection = manualSelection;
		if (previous == null || picked)
		{
			_route.Clear();
			return;
		}

		// Windows may already have fallen back to a different speaker by the removal callback.
		if (_route.Count > 0 && !active.ContainsKey(_route[^1]))
		{
			_route.RemoveAll(id => !active.ContainsKey(id));
			if (_route.Count == 0) return;
			string restore = _route[^1];
			if (restore == current || switchOutput(restore))
				_lastDefault = restore;
			else
				_route.Clear();
			if (_route.Count == 1) _route.Clear();
			return;
		}

		if (resuming || current is null || !active.ContainsKey(current))
		{
			if (current != before) _route.Clear();
			return;
		}

		if (current != before)
		{
			// Windows can select a newly arrived headset before sending the add notification.
			if (before != null && active.ContainsKey(before) && !previous.ContainsKey(current) && active[current].IsHeadphone)
			{
				if (_route.Count == 0) _route.Add(before);
				_route.Add(current);
			}
			else _route.Clear(); // A switch between available outputs belongs to the user.
			return;
		}

		// A hands-free profile arriving late is not a new headset. Only upgrade to stereo
		// if we routed the first profile ourselves and the user hasn't changed outputs.
		bool IsArrival(PlaybackEndpoint output)
		{
			if (!output.IsHeadphone || previous.ContainsKey(output.Id)) return false;
			if (output.Container == Guid.Empty || !previous.Values.Any(p => p.IsHeadphone && p.Container == output.Container)) return true;
			var playing = active[current];
			return _route.Count > 0 && playing.Container == output.Container &&
				playing.FormFactor == PlaybackEndpoint.Headset && output.FormFactor == PlaybackEndpoint.Headphones;
		}
		var next = outputs.Where(IsArrival)
			.OrderBy(output => output.FormFactor).FirstOrDefault();
		if (next.Id == null || next.Id == current || !switchOutput(next.Id)) return;
		if (_route.Count == 0) _route.Add(current);
		_route.Add(next.Id);
		_lastDefault = next.Id;
	}
}
