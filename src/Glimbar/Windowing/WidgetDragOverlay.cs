using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.Platform.Interop;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class WidgetDragOverlay : IDisposable
{
	private OverlaySurface? _vertical;
	private OverlaySurface? _horizontal;
	private OverlaySurface? _badge;
	private bool _hasGuideState;
	private (int Left, int Top, int Right, int Bottom) _guideArea;
	private double? _guideX;
	private double? _guideY;
	private double _guideScale;
	private (int Left, int Top, int Right, int Bottom) _badgeWidget;
	private (int Left, int Top, int Right, int Bottom) _badgeArea;
	private int _badgePercent = int.MinValue;
	private double _badgeScale;

	public void ShowGuides(NativeRect workArea, double? guideX, double? guideY, double scale)
	{
		var areaKey = (workArea.Left, workArea.Top, workArea.Right, workArea.Bottom);
		if (_hasGuideState && areaKey == _guideArea && guideX == _guideX && guideY == _guideY &&
			Math.Abs(scale - _guideScale) < 0.001)
			return;
		_hasGuideState = true;
		_guideArea = areaKey;
		_guideX = guideX;
		_guideY = guideY;
		_guideScale = scale;
		if (guideX is double x)
		{
			_vertical ??= new OverlaySurface();
			float dipScale = (float)Math.Clamp(scale, 1.0, 4.0);
			int width = Math.Max(5, (int)Math.Ceiling(9 * dipScale));
			int left = (int)Math.Round(x) - width / 2;
			int height = Math.Max(1, workArea.Height);
			_vertical.Render(left, workArea.Top, width, height, canvas =>
				DrawVerticalGuide(canvas, width, height, dipScale));
		}
		else
		{
			_vertical?.Hide();
		}

		if (guideY is double y)
		{
			_horizontal ??= new OverlaySurface();
			float dipScale = (float)Math.Clamp(scale, 1.0, 4.0);
			int height = Math.Max(5, (int)Math.Ceiling(9 * dipScale));
			int top = (int)Math.Round(y) - height / 2;
			int width = Math.Max(1, workArea.Width);
			_horizontal.Render(workArea.Left, top, width, height, canvas =>
				DrawHorizontalGuide(canvas, width, height, dipScale));
		}
		else
		{
			_horizontal?.Hide();
		}
	}

	public void ShowSizeBadge(NativeRect workArea, NativeRect widgetBounds, int percent, double scale)
	{
		var areaKey = (workArea.Left, workArea.Top, workArea.Right, workArea.Bottom);
		var widgetKey = (widgetBounds.Left, widgetBounds.Top, widgetBounds.Right, widgetBounds.Bottom);
		if (percent == _badgePercent && areaKey == _badgeArea && widgetKey == _badgeWidget &&
			Math.Abs(scale - _badgeScale) < 0.001)
			return;
		_badgePercent = percent;
		_badgeArea = areaKey;
		_badgeWidget = widgetKey;
		_badgeScale = scale;
		_badge ??= new OverlaySurface();
		float dipScale = (float)Math.Clamp(scale, 1.0, 4.0);
		string text = percent.ToString() + "%";
		using var font = new SKFont(SKTypeface.Default, 13f * dipScale);
		float textWidth = font.MeasureText(text);
		int width = (int)Math.Ceiling(textWidth + 20f * dipScale);
		int height = (int)Math.Ceiling(28f * dipScale);
		int gap = (int)Math.Ceiling(8f * dipScale);
		int x = widgetBounds.Right - width;
		int y = widgetBounds.Bottom + gap;
		if (y + height > workArea.Bottom)
			y = widgetBounds.Top - height - gap;
		x = Math.Clamp(x, workArea.Left + 4, Math.Max(workArea.Left + 4, workArea.Right - width - 4));
		y = Math.Clamp(y, workArea.Top + 4, Math.Max(workArea.Top + 4, workArea.Bottom - height - 4));
		_badge.Render(x, y, width, height, canvas =>
			DrawSizeBadge(canvas, width, height, text, font, dipScale));
	}

	internal static void DrawVerticalGuide(SKCanvas canvas, int width, int height, float dipScale)
	{
		float center = width / 2f;
		using var glow = new SKPaint
		{
			IsAntialias = true,
			StrokeWidth = Math.Max(4f, 7f * dipScale),
			Color = new SKColor(10, 132, 255, 42)
		};
		canvas.DrawLine(center, 0, center, height, glow);
		using var line = new SKPaint
		{
			IsAntialias = true,
			StrokeWidth = Math.Max(1.5f, 2f * dipScale),
			Color = new SKColor(66, 166, 255, 242)
		};
		canvas.DrawLine(center, 0, center, height, line);
	}

	internal static void DrawHorizontalGuide(SKCanvas canvas, int width, int height, float dipScale)
	{
		float center = height / 2f;
		using var glow = new SKPaint
		{
			IsAntialias = true,
			StrokeWidth = Math.Max(4f, 7f * dipScale),
			Color = new SKColor(10, 132, 255, 42)
		};
		canvas.DrawLine(0, center, width, center, glow);
		using var line = new SKPaint
		{
			IsAntialias = true,
			StrokeWidth = Math.Max(1.5f, 2f * dipScale),
			Color = new SKColor(66, 166, 255, 242)
		};
		canvas.DrawLine(0, center, width, center, line);
	}

	internal static void DrawSizeBadge(SKCanvas canvas, int width, int height, string text, SKFont font, float dipScale)
	{
		SKRect bounds = SKRect.Create(width, height);
		float radius = 10f * dipScale;
		using var background = new SKPaint
		{
			IsAntialias = true,
			Color = new SKColor(23, 24, 29, 240)
		};
		canvas.DrawRoundRect(bounds, radius, radius, background);
		using var border = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = Math.Max(1f, dipScale),
			Color = new SKColor(10, 132, 255, 170)
		};
		float inset = border.StrokeWidth / 2f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -inset, -inset), Math.Max(0, radius - inset), Math.Max(0, radius - inset), border);
		using var foreground = new SKPaint
		{
			IsAntialias = true,
			Color = SKColors.White
		};
		SKFontMetrics metrics = font.Metrics;
		float textHeight = metrics.Descent - metrics.Ascent;
		float baseline = (height - textHeight) / 2f - metrics.Ascent;
		canvas.DrawText(text, width / 2f, baseline, SKTextAlign.Center, font, foreground);
	}

	public void HideSizeBadge()
	{
		_badge?.Hide();
	}

	public void Dispose()
	{
		_vertical?.Dispose();
		_horizontal?.Dispose();
		_badge?.Dispose();
		_vertical = null;
		_horizontal = null;
		_badge = null;
	}

	private sealed class OverlaySurface : IDisposable
	{
		private readonly Window _window;
		private readonly LayeredWidgetSurface _surface = new();
		private nint _handle;

		public OverlaySurface()
		{
			_window = new Window
			{
				WindowStyle = WindowStyle.None,
				AllowsTransparency = false,
				Background = Brushes.Transparent,
				ShowInTaskbar = false,
				ShowActivated = false,
				Focusable = false,
				IsHitTestVisible = false,
				Topmost = true,
				ResizeMode = ResizeMode.NoResize,
				WindowStartupLocation = WindowStartupLocation.Manual,
				Left = -32000,
				Top = -32000,
				Width = 1,
				Height = 1
			};
			_window.SourceInitialized += OnSourceInitialized;
			_window.Show();
		}

		private void OnSourceInitialized(object? sender, EventArgs e)
		{
			_handle = new WindowInteropHelper(_window).Handle;
			const int extendedStyle = -20;
			const long layered = 0x80000;
			const long transparent = 0x20;
			const long toolWindow = 0x80;
			const long noActivate = 0x08000000;
			long style = Win32NativeApi.GetWindowLongPtr(_handle, extendedStyle);
			Win32NativeApi.SetWindowLongPtr(_handle, extendedStyle,
				(nint)(style | layered | transparent | toolWindow | noActivate));
			if (HwndSource.FromHwnd(_handle) is { } source)
			{
				source.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
				{
					switch (message)
					{
						case 15:
							Win32NativeApi.ValidateRect(hwnd, 0);
							_surface.UpdateWindow(hwnd);
							handled = true;
							return 0;
						case 20:
							handled = true;
							return 1;
					}
					return 0;
				});
			}
		}

		public void Render(int x, int y, int width, int height, Action<SKCanvas> paint)
		{
			if (_handle == 0 || width <= 0 || height <= 0)
				return;
			var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var bitmap = new SKBitmap(info);
			using (var canvas = new SKCanvas(bitmap))
			{
				canvas.Clear(SKColors.Transparent);
				paint(canvas);
				canvas.Flush();
			}
			byte[] pixels = bitmap.Bytes;
			Win32NativeApi.ShowWindow(_handle, 4);
			Win32NativeApi.SetWindowPos(_handle, -1, x, y, width, height, 0x0004 | 0x0010);
			_surface.Update(_handle, pixels, width, height, WidgetSurfaceChrome.Hidden);
		}

		public void Hide()
		{
			if (_handle != 0)
				Win32NativeApi.ShowWindow(_handle, 0);
		}

		public void Dispose()
		{
			_handle = 0;
			if (_window.IsLoaded)
				_window.Close();
			_surface.Dispose();
		}
	}
}
