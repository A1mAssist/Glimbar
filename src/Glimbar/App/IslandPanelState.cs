using System.Collections.Generic;
using Glimbar.Core.Widgets;
using Glimbar.Scene;

namespace Glimbar.App;

// Read-only view of which card panels are actually showing across the island windows.
internal sealed class IslandPanelState
{
	private readonly IReadOnlyList<IslandWindow> _windows;

	internal IslandPanelState(IReadOnlyList<IslandWindow> windows)
	{
		_windows = windows;
	}

	internal bool IsExpanded(CardPanel panel)
	{
		foreach (IslandWindow window in _windows)
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	internal bool IsVisible(CardPanel panel)
	{
		foreach (IslandWindow window in _windows)
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel) && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	internal bool HasOpenControlsPanel()
	{
		foreach (IslandWindow window in _windows)
			if (IsControlsPanelOpen(window))
				return true;
		return false;
	}

	internal bool HasOpenVolumeControl()
	{
		foreach (IslandWindow window in _windows)
			if (IsControlsPanelOpen(window) || IsMediaPanelOpen(window))
				return true;
		return false;
	}

	internal bool HasOpenMediaPanel()
	{
		foreach (IslandWindow window in _windows)
			if (IsMediaPanelOpen(window))
				return true;
		return false;
	}

	internal bool HasOpenPanel()
	{
		foreach (IslandWindow window in _windows)
			if (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel)
				return true;
		return false;
	}

	internal static bool IsControlsPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Controls;

	internal static bool IsMediaPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Media;
}
