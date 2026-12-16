using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Platform.Interop;

// Accessed under KeyboardLayoutService.InputModeSync. A focus change does not
// publish an empty intermediate state while its asynchronous read is pending.
internal sealed class KeyboardInputModeCache
{
	private const long ValidMilliseconds = 1500;
	private const int MaxCachedTargets = 64;
	private readonly Dictionary<(nint Window, long Layout), (bool Mode, long Expires)> _modes = new();
	private readonly Dictionary<long, bool> _profiles = new();
	private (nint Window, long Layout) _target;
	private bool? _mode;
	private long _expires;
	private Request? _pendingRead;

	internal sealed record Request(nint Window, long Layout, uint ThreadId);

	internal void SelectTarget(nint window, long layout, long now)
	{
		if (_target == (window, layout)) return;
		long previousLayout = _target.Layout;
		_target = (window, layout);
		_pendingRead = null;
		if (_modes.TryGetValue(_target, out var cached) && now < cached.Expires)
		{
			_mode = cached.Mode;
			_expires = cached.Expires;
		}
		else if (previousLayout != layout)
		{
			_mode = null;
			_expires = 0;
		}
	}

	internal Request? BeginRead(uint threadId)
	{
		if (_pendingRead is not null || _target.Window == 0 || threadId == 0) return null;
		return _pendingRead = new Request(_target.Window, _target.Layout, threadId);
	}

	internal void CompleteRead(Request request, bool? mode, bool? isPinyin, long now)
	{
		if (!ReferenceEquals(_pendingRead, request)) return;
		_pendingRead = null;
		if (isPinyin is { } knownProfile) _profiles[request.Layout] = knownProfile;
		if (mode is { } knownMode) StoreMode(knownMode, now);
	}

	internal void PublishToggle(nint window, long layout, bool? mode, long now)
	{
		if (_target != (window, layout)) return;
		_pendingRead = null;
		if (mode is { } knownMode) StoreMode(knownMode, now);
	}

	internal (bool? ChineseMode, bool IsMicrosoftPinyin) Get(long layout, long now) =>
		_target.Layout == layout
			? (now < _expires ? _mode : null, _profiles.TryGetValue(layout, out bool pinyin) && pinyin)
			: default;

	private void StoreMode(bool mode, long now)
	{
		_mode = mode;
		_expires = now + ValidMilliseconds;
		if (_modes.Count >= MaxCachedTargets && !_modes.ContainsKey(_target))
			_modes.Remove(_modes.MinBy(pair => pair.Value.Expires).Key);
		_modes[_target] = (mode, _expires);
	}
}
