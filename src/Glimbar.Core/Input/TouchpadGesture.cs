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
public readonly record struct TouchpadGesture(int Fingers, TouchpadDirection Direction, TouchpadPhase Phase, double Progress);
