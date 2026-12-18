using System;
using System.Windows;
using System.Windows.Media;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal sealed class ChoicePetPreview : FrameworkElement
{
	private readonly string[] _rows;
	private readonly Brush _coat;
	private readonly Brush _eye;

	public ChoicePetPreview(PetKind kind, Color foreground, Color background)
	{
		_rows = PetCatalog.Get(kind).GetClip(PetClip.Sit).Frames[0].Rows;
		_coat = new SolidColorBrush(foreground);
		_coat.Freeze();
		_eye = new SolidColorBrush(background);
		_eye.Freeze();
		Width = 62.0;
		Height = 46.0;
		SnapsToDevicePixels = true;
		UseLayoutRounding = true;
		RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
	}

	protected override void OnRender(DrawingContext drawingContext)
	{
		if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
			return;
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		double pixelSize = Math.Floor(Math.Min(ActualWidth * dpi.DpiScaleX / 16.0, ActualHeight * dpi.DpiScaleY / 12.0));
		pixelSize = Math.Max(1.0, pixelSize);
		double cellWidth = pixelSize / dpi.DpiScaleX;
		double cellHeight = pixelSize / dpi.DpiScaleY;
		double left = Math.Round((ActualWidth * dpi.DpiScaleX - 16.0 * pixelSize) / 2.0) / dpi.DpiScaleX;
		double top = Math.Round((ActualHeight * dpi.DpiScaleY - 12.0 * pixelSize) / 2.0) / dpi.DpiScaleY;
		for (int row = 0; row < 12 && row < _rows.Length; row++)
		{
			string pixels = _rows[row];
			for (int column = 0; column < 16 && column < pixels.Length; column++)
			{
				char pixel = pixels[column];
				if (pixel == '.')
					continue;
				drawingContext.DrawRectangle(
					pixel == 'o' ? _eye : _coat,
					null,
					new Rect(left + column * cellWidth, top + row * cellHeight, cellWidth, cellHeight));
			}
		}
	}
}
