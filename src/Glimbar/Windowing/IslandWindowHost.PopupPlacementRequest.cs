using System;
using System.Windows;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class PopupPlacementRequest
	{
		public bool IsClosed;

		public required Window PopupWindow;

		public PopupPlacement TargetPlacement;

		public bool AnimateOnShow;

		public required FrameworkElement AnimationTarget;

		public required Action? OnShown;

		public bool ShowSystemBorder { get; init; } = true;

		internal void OnWindowClosed(object? _, EventArgs e)
		{
			IsClosed = true;
		}

		internal void SchedulePlacement() => RunAfterFrames(ApplyPlacement, 2);

		private void ApplyPlacement()
		{
			if (IsClosed) return;
			ResizeAndCenterWindow(PopupWindow, TargetPlacement.Rect, SetTargetBounds);
			WindowBackdrop.ClearRegion(PopupWindow);
			if (AnimateOnShow) AnimatePopIn(AnimationTarget);
			RunAfterFrames(ApplyWindowTheme, 4);
			OnShown?.Invoke();
		}

		private void SetTargetBounds() => SetWindowBounds(PopupWindow, TargetPlacement.Rect);

		private void ApplyWindowTheme()
		{
			if (IsClosed) return;
			if (ShowSystemBorder) SetWindowBorderColor(PopupWindow, true);
			SetWindowDarkMode(PopupWindow, true);
		}

		internal void OnBackdropReady()
		{
			if (!IsClosed)
			{
				SchedulePlacement();
			}
		}
	}
}
