using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ShowWidgetDragPreview(TilePicture picture, NativeRect origin, Action<double, double> onDrop)
	{
		double widthDip = picture.WidthDip;
		double heightDip = picture.HeightDip;
		var preview = new Window
		{
			WindowStyle = WindowStyle.None,
			AllowsTransparency = true,
			Background = Brushes.Transparent,
			ShowInTaskbar = false,
			ShowActivated = false,
			Topmost = true,
			Opacity = 0.85,
			SizeToContent = SizeToContent.WidthAndHeight,
			IsHitTestVisible = false
		};
		ResizeWindowToPicture(preview, picture);
		preview.SourceInitialized += (_, _) => SetClickThrough(preview, true);
		preview.Show();
		var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
		int primaryButton = GetPrimaryMouseButtonKey();
		timer.Tick += UpdatePreview;
		preview.Closed += (_, _) => timer.Stop();
		timer.Start();
		UpdatePreview(null, EventArgs.Empty);

		void UpdatePreview(object? sender, EventArgs args)
		{
			try
			{
				if (!Win32NativeApi.GetCursorPos(out var cursor)) return;
				double scale = VisualTreeHelper.GetDpi(preview).DpiScaleX;
				int left = cursor.X - (int)(widthDip * scale / 2);
				int top = cursor.Y - (int)(heightDip * scale / 2);
				const uint noSizeOrActivate = 0x0001 | 0x0010;
				Win32NativeApi.SetWindowPos(new WindowInteropHelper(preview).Handle, 0, left, top, 0, 0, noSizeOrActivate);
				if ((Win32NativeApi.GetAsyncKeyState(primaryButton) & 0x8000) != 0) return;

				timer.Stop();
				preview.Close();
				if (IsDropNearIsland(origin, cursor.X, cursor.Y)) return;
				double systemScale = GetSystemDpiScale();
				onDrop(left / systemScale, top / systemScale);
			}
			catch (Exception error)
			{
				timer.Stop();
				if (preview.IsVisible) preview.Close();
				AppLogger.Log("Widget drag: " + error.Message);
			}
		}
	}

	internal static bool IsDropNearIsland(NativeRect origin, int x, int y)
	{
		const int margin = 24;
		return x >= origin.Left - margin && x <= origin.Right + margin &&
			y >= origin.Top - margin && y <= origin.Bottom + margin;
	}
}
