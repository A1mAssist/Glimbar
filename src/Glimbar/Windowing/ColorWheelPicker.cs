using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Glimbar.Core.Formatting;
using Hsv = Glimbar.Core.Formatting.HsvColorSpace.HsvColorSpaceValue;

namespace Glimbar.Windowing;

internal sealed class ColorWheelPicker : StackPanel
{
	private const int WheelDiameter = 148;
	private const double WheelRadius = WheelDiameter / 2.0;
	private const double KnobSize = 16;
	private const double TrackHeight = 14;
	private static readonly Lazy<WriteableBitmap> SharedWheelBitmap = new(CreateWheelBitmap);

	private readonly Action<string> _onColorChanged;
	private readonly Image _wheelImage;
	private readonly Ellipse _valueOverlay;
	private readonly Ellipse _wheelKnob;
	private readonly Border _valueTrack;
	private readonly Border _valueKnob;
	private readonly TextBlock _hexLabel;
	private Hsv _hsv;

	public ColorWheelPicker(string hexColor, Brush foregroundBrush, FontFamily fontFamily, Action<string> onColorChanged)
	{
		_onColorChanged = onColorChanged;
		_hsv = HsvColorSpace.FromHexOrWhite(hexColor);
		Width = WheelDiameter;

		var wheel = new Canvas
		{
			Width = WheelDiameter,
			Height = WheelDiameter,
			Background = Brushes.Transparent,
			Cursor = Cursors.Cross
		};
		_wheelImage = new Image { Width = WheelDiameter, Height = WheelDiameter };
		RenderOptions.SetBitmapScalingMode(_wheelImage, BitmapScalingMode.HighQuality);
		_valueOverlay = new Ellipse
		{
			Width = WheelDiameter,
			Height = WheelDiameter,
			Fill = Brushes.Black,
			IsHitTestVisible = false
		};
		_wheelKnob = new Ellipse
		{
			Width = KnobSize,
			Height = KnobSize,
			Stroke = Brushes.White,
			StrokeThickness = 2,
			IsHitTestVisible = false,
			Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.7 }
		};
		wheel.Children.Add(_wheelImage);
		wheel.Children.Add(_valueOverlay);
		wheel.Children.Add(_wheelKnob);
		AttachDragHandlers(wheel, UpdateFromWheelPoint);
		Children.Add(wheel);

		var valueSlider = new Canvas
		{
			Width = WheelDiameter,
			Height = KnobSize,
			Background = Brushes.Transparent,
			Cursor = Cursors.SizeWE,
			Margin = new Thickness(0, 12, 0, 0)
		};
		_valueTrack = new Border
		{
			Width = WheelDiameter,
			Height = TrackHeight,
			CornerRadius = new CornerRadius(TrackHeight / 2),
			BorderBrush = new SolidColorBrush(Color.FromArgb(85, 128, 128, 128)),
			BorderThickness = new Thickness(1)
		};
		_valueKnob = new Border
		{
			Width = KnobSize,
			Height = KnobSize,
			CornerRadius = new CornerRadius(KnobSize / 2),
			BorderBrush = Brushes.White,
			BorderThickness = new Thickness(2),
			Background = Brushes.Transparent,
			IsHitTestVisible = false
		};
		Canvas.SetTop(_valueTrack, (KnobSize - TrackHeight) / 2);
		valueSlider.Children.Add(_valueTrack);
		valueSlider.Children.Add(_valueKnob);
		AttachDragHandlers(valueSlider, UpdateFromValuePoint);
		Children.Add(valueSlider);
		IsVisibleChanged += (_, _) =>
		{
			if (IsVisible)
			{
				_wheelImage.Source ??= SharedWheelBitmap.Value;
			}
		};

		_hexLabel = new TextBlock
		{
			Foreground = foregroundBrush,
			FontFamily = fontFamily,
			FontSize = 12,
			Margin = new Thickness(0, 8, 0, 0),
			HorizontalAlignment = HorizontalAlignment.Center
		};
		Children.Add(_hexLabel);
		RefreshPreview();
	}

	private static void AttachDragHandlers(Canvas canvas, Action<Point> onDrag)
	{
		canvas.MouseLeftButtonDown += (_, e) =>
		{
			canvas.CaptureMouse();
			onDrag(e.GetPosition(canvas));
			e.Handled = true;
		};
		canvas.MouseMove += (_, e) =>
		{
			if (canvas.IsMouseCaptured)
			{
				onDrag(e.GetPosition(canvas));
			}
		};
		canvas.MouseLeftButtonUp += (_, _) => canvas.ReleaseMouseCapture();
	}

	internal void UpdateFromWheelPoint(Point point)
	{
		var (hue, saturation) = HsvColorSpace.PointToHueSaturation(point.X - WheelRadius, point.Y - WheelRadius, WheelRadius);
		// Picking a hue from near-black should make the selected color visible.
		SelectColor(new Hsv(hue, saturation, _hsv.Value < 0.05 ? 1 : _hsv.Value));
	}

	internal void UpdateFromValuePoint(Point point) =>
		SelectColor(_hsv with { Value = Math.Clamp(point.X / WheelDiameter, 0, 1) });

	private void SelectColor(Hsv color)
	{
		_hsv = color;
		RefreshPreview();
		_onColorChanged(_hexLabel.Text);
	}

	private void RefreshPreview()
	{
		var (x, y) = HsvColorSpace.HueSaturationToPoint(_hsv.Hue, _hsv.Saturation, WheelRadius);
		Canvas.SetLeft(_wheelKnob, WheelRadius + x - KnobSize / 2);
		Canvas.SetTop(_wheelKnob, WheelRadius + y - KnobSize / 2);
		_valueOverlay.Opacity = 1 - _hsv.Value;
		var (red, green, blue) = HsvColorSpace.ToRgb(_hsv with { Value = 1 });
		_valueTrack.Background = new LinearGradientBrush(Colors.Black, Color.FromRgb(red, green, blue), 0);
		Canvas.SetLeft(_valueKnob, _hsv.Value * WheelDiameter - KnobSize / 2);
		_hexLabel.Text = HsvColorSpace.ToHex(_hsv);
	}

	private static WriteableBitmap CreateWheelBitmap()
	{
		const int diameter = WheelDiameter * 2;
		const double radius = diameter / 2.0;
		const int stride = diameter * 4;
		var pixels = new byte[stride * diameter];
		for (int y = 0; y < diameter; y++)
		{
			double dy = y + 0.5 - radius;
			for (int x = 0; x < diameter; x++)
			{
				double dx = x + 0.5 - radius;
				double coverage = Math.Clamp(radius - Math.Sqrt(dx * dx + dy * dy), 0, 1);
				if (coverage == 0)
				{
					continue;
				}

				var (hue, saturation) = HsvColorSpace.PointToHueSaturation(dx, dy, radius);
				var (red, green, blue) = HsvColorSpace.ToRgb(new Hsv(hue, saturation, 1));
				int offset = y * stride + x * 4;
				pixels[offset] = (byte)(blue * coverage);
				pixels[offset + 1] = (byte)(green * coverage);
				pixels[offset + 2] = (byte)(red * coverage);
				pixels[offset + 3] = (byte)(255 * coverage);
			}
		}
		var bitmap = new WriteableBitmap(diameter, diameter, 96, 96, PixelFormats.Pbgra32, null);
		bitmap.WritePixels(new Int32Rect(0, 0, diameter, diameter), pixels, stride, 0);
		bitmap.Freeze();
		return bitmap;
	}
}
