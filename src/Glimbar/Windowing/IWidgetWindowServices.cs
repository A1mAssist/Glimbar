using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal interface IWidgetWindowServices
{
	Dispatcher GetUiDispatcher();
	AppSettings GetWidgetMenuSettings();
	string DayClockStyle { get; }
	string DayClockColor { get; }
	Brush WindowSurfaceBrush { get; }
	Brush ControlBorderBrush { get; }
	Brush PrimaryTextBrush { get; }
	FontFamily BodyFontFamily { get; }
	void ApplyWindowThemeResources(Window window);
	void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
		Action<int, PixelRect>? onCommandAtItem = null, PixelRect? submenuOf = null);
}
