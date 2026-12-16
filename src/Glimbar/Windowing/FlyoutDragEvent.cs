using System;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal enum FlyoutDragPhase
{
	Start,
	Move,
	End,
	Cancel
}

internal readonly record struct FlyoutDragEvent(string Key, PixelPoint Point, FlyoutDragPhase Phase,
	bool Inside = false, string? BeforeKey = null);

internal readonly record struct FlyoutDropResult(bool Inside, string? BeforeKey);
