using System;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarPanelLayout
{
	public const int PositionTolerancePixels = 2;
	private const int MinPanelDimensionPixels = 100;

	/// <summary>Returns the left edge that centers the panel over a taskbar slot, or null to keep its position.</summary>
	public static int? GetPanelLeftCenteredOnSlot(
		int currentLeft, int panelWidth, int slotLeft, int slotRight, int monitorLeft, int monitorRight)
	{
		if (slotRight <= slotLeft)
		{
			return null;
		}

		// Halve the widths separately to preserve the pixel chosen for odd widths and negative coordinates.
		int slotCenter = slotLeft + (slotRight - slotLeft) / 2;
		int centeredLeft = slotCenter - panelWidth / 2;
		return GetHorizontalAdjustment(currentLeft, panelWidth, centeredLeft, monitorLeft, monitorRight);
	}

	/// <summary>Returns the left edge that places the panel beside a vertical taskbar, or null to keep its position.</summary>
	public static int? GetPanelLeftBesideBar(
		int currentLeft, int panelWidth, bool barOnLeft, int barLeft, int barRight, int monitorLeft, int monitorRight)
	{
		if (barRight <= barLeft)
		{
			return null;
		}

		// A right-hand bar only pushes overlapping panels away. Keep any gap Windows already left.
		if (!barOnLeft && currentLeft + panelWidth <= barLeft)
		{
			return null;
		}

		int adjacentLeft = barOnLeft ? barRight : barLeft - panelWidth;
		return GetHorizontalAdjustment(currentLeft, panelWidth, adjacentLeft, monitorLeft, monitorRight);
	}

	private static int? GetHorizontalAdjustment(
		int currentLeft, int panelWidth, int requestedLeft, int monitorLeft, int monitorRight)
	{
		if (panelWidth <= 0 || monitorRight - monitorLeft < panelWidth)
		{
			return null;
		}

		int targetLeft = Math.Clamp(requestedLeft, monitorLeft, monitorRight - panelWidth);
		return Math.Abs(targetLeft - currentLeft) > PositionTolerancePixels ? targetLeft : null;
	}

	/// <summary>Checks whether the panel is large enough for window placement.</summary>
	public static bool IsLargeEnoughForPlacement(PanelPlace panel) =>
		MeetsMinimumSize(panel.Right - panel.Left, panel.Bottom - panel.Top);

	private static bool MeetsMinimumSize(int width, int height) =>
		width >= MinPanelDimensionPixels && height >= MinPanelDimensionPixels;

	/// <summary>Anchors the panel to the target monitor's right edge, scaling its width and vertical margins.</summary>
	public static PanelPlace MapPanelToMonitor(
		PanelPlace panel, PanelPlace sourceMonitor, double sourceDpiScale, PanelPlace targetMonitor, double targetDpiScale)
	{
		double dpiRatio = sourceDpiScale > 0 && targetDpiScale > 0 ? targetDpiScale / sourceDpiScale : 1.0;
		int ScalePixels(int pixels) => (int)Math.Round(pixels * dpiRatio);

		int monitorWidth = targetMonitor.Right - targetMonitor.Left;
		int panelWidth = Math.Min(ScalePixels(panel.Right - panel.Left), monitorWidth);
		int topMargin = ScalePixels(panel.Top - sourceMonitor.Top);
		int bottomMargin = ScalePixels(sourceMonitor.Bottom - panel.Bottom);

		return new PanelPlace(
			targetMonitor.Right - panelWidth,
			Math.Max(targetMonitor.Top, targetMonitor.Top + topMargin),
			targetMonitor.Right,
			Math.Min(targetMonitor.Bottom, targetMonitor.Bottom - bottomMargin));
	}

	/// <summary>Expands the visible region upward from the window bottom after a DPI increase.</summary>
	public static PanelPlace? GetExpandedWindowRegion(
		PanelPlace currentRegion, PanelPlace? lastAppliedRegion, int windowWidth, int windowHeight, double dpiRatio)
	{
		if (dpiRatio <= 1.0 || !MeetsMinimumSize(windowWidth, windowHeight))
		{
			return null;
		}

		// Repeated placement attempts can read back the region we just applied.
		if (currentRegion == lastAppliedRegion ||
			currentRegion.Right <= currentRegion.Left || currentRegion.Bottom <= currentRegion.Top)
		{
			return null;
		}

		int regionHeight = currentRegion.Bottom - currentRegion.Top;
		int scaledHeight = Math.Min(windowHeight, (int)Math.Ceiling(regionHeight * dpiRatio));
		var expandedRegion = new PanelPlace(0, windowHeight - scaledHeight, windowWidth, windowHeight);
		return expandedRegion == currentRegion ? null : expandedRegion;
	}
}
