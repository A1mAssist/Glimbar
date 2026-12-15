namespace Glimbar.Windowing;

internal record struct FlyoutPress(string Key, bool RightButton, bool Down,
	(int Left, int Top, int Right, int Bottom) Cell, nint Front);
