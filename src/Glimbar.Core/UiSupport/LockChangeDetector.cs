using Glimbar.Core.Input;

namespace Glimbar.Core.UiSupport;

public static class LockChangeDetector
{
	public static LockChange? DetectChange(LockState? previous, LockState current)
	{
		if (previous is not { } before) return null;
		if (before.CapsLock != current.CapsLock) return new(LockKey.CapsLock, current.CapsLock);
		if (before.NumLock != current.NumLock) return new(LockKey.NumLock, current.NumLock);
		if (before.ScrollLock != current.ScrollLock) return new(LockKey.ScrollLock, current.ScrollLock);
		return null;
	}
}
