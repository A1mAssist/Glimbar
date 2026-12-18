namespace Glimbar.Windowing;

internal enum FlyoutHoverPhase
{
	Enter,
	Move,
	Leave
}

internal readonly record struct FlyoutHover(
	string Key,
	FlyoutHoverPhase Phase,
	(int Left, int Top, int Right, int Bottom) Cell,
	int CursorX,
	int CursorY);
