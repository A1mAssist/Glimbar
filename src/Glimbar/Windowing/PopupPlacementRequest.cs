using System;
using System.Windows;

namespace Glimbar.Windowing;

internal sealed class PopupPlacementRequest
{
	private readonly PopupService _owner;

	public bool IsClosed;

	public required Window PopupWindow;

	public PopupPlacement TargetPlacement;

	public bool AnimateOnShow;

	public required FrameworkElement AnimationTarget;

	public required Action? OnShown;

	public bool ShowSystemBorder { get; init; } = true;

	internal PopupPlacementRequest(PopupService owner)
	{
		_owner = owner;
	}

	internal void OnWindowClosed(object? _, EventArgs e)
	{
		IsClosed = true;
	}

	internal void SchedulePlacement() => _owner.RunAfterFrames(ApplyPlacement, 2);

	private void ApplyPlacement()
	{
		if (IsClosed) return;
		_owner.ResizeAndCenterWindow(PopupWindow, TargetPlacement.Rect, SetTargetBounds);
		WindowBackdrop.ClearRegion(PopupWindow);
		if (AnimateOnShow) _owner.AnimatePopIn(AnimationTarget);
		_owner.RunAfterFrames(ApplyWindowTheme, 4);
		OnShown?.Invoke();
	}

	private void SetTargetBounds() => _owner.SetWindowBounds(PopupWindow, TargetPlacement.Rect);

	private void ApplyWindowTheme()
	{
		if (IsClosed) return;
		if (ShowSystemBorder) _owner.SetWindowBorderColor(PopupWindow, true);
		_owner.SetWindowDarkMode(PopupWindow, true);
	}

	internal void OnBackdropReady()
	{
		if (!IsClosed)
		{
			SchedulePlacement();
		}
	}
}
