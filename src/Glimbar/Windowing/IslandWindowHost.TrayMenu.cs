using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
		Action? closed = null, (int Left, int Top, int Right, int Bottom)? clearOf = null, PixelPoint? anchorPoint = null,
		Action<int, PixelRect>? onCommandAtItem = null, Action? dismissed = null, PixelRect? submenuOf = null) =>
		_trayMenuService.ShowTrayMenu(settings, items, onCommand, closed, clearOf, anchorPoint, onCommandAtItem, dismissed, submenuOf);

	internal static Size MeasureTrayMenuCard(Border card) => _trayMenuService.MeasureTrayMenuCard(card);

	private static void ShowSettingsMenu(FrameworkElement opener, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand) =>
		_trayMenuService.ShowSettingsMenu(_settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings(), opener, items, onCommand);

	internal static Border CreateTrayMenuCard(IReadOnlyList<TrayMenuItem> items, bool animate, double availableWidth,
		double availableHeight, Action<int, FrameworkElement> onCommand) =>
		_trayMenuService.CreateTrayMenuCard(items, animate, availableWidth, availableHeight, onCommand);
}
