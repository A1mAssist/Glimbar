namespace Glimbar.Core.Input;

public enum TouchpadAction
{
	None,
	Overview,
	ShowDesktop,
	SwitchWindows,
	SwitchDesktops,
	Search,
	Notifications,
	Launchpad
}

public enum TouchpadDirection { Up, Down, Left, Right, Tap }

public enum TouchpadPhase { Update, Commit, Cancel }

// Direction follows the fingers, not scrolling preferences. Retraction reduces progress on the same axis.
public readonly record struct TouchpadGesture(int Fingers, TouchpadDirection Direction, TouchpadPhase Phase, double Progress)
{
	// Forward travel in physical millimetres. Horizontal gestures keep reporting it past full progress
	// so a window ring can move through several cards and settle back before release.
	public double Distance { get; init; }
}
