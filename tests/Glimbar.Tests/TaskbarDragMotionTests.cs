using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarDragMotionTests
{
	[Fact]
	public void DragSwell_RaisesAndWidensTaskbarStripAroundDraggedIcon()
	{
		const int width = 160;
		const int height = 100;
		using var normal = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var dragged = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var renderer = new TaskbarOverlayRenderer { Theme = ThemePalette.Resolve("black", "white") };
		var layout = TaskbarLayoutBuilder.ArrangeSlots([new TaskbarSlot(TaskbarSlotKind.App, 42, 0, "mail")]);
		var scene = new TaskbarScene(
			[new TaskbarApp("mail", "Mail", null, [], true)],
			new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty,
			new DateTime(2026, 1, 2, 10, 15, 0), _ => true);

		void Draw(SKBitmap bitmap, TaskbarPointer pointer)
		{
			using var canvas = new SKCanvas(bitmap);
			canvas.Clear(SKColors.Transparent);
			renderer.DrawTaskbar(canvas, 1f, width, height, scene, layout, layout.Width, pointer);
		}

		Draw(normal, new TaskbarPointer(-1, -1, null, 0));
		const float peak = 0.4f;
		const float slotWidth = 42f;
		float extra = peak * slotWidth * TaskbarLayoutMetrics.SwellWidthFactor;
		var drag = new TaskbarPointer(-1, -1, null, 0)
		{
			Dragged = 0,
			Moved = new Dictionary<int, float> { [0] = 0f },
			DraggedScale = 1.4f,
			DragSwell = new DockSwell([], [], [], extra, peak, layout.Slots[0].X + slotWidth / 2f)
		};
		Draw(dragged, drag);

		// The strip top rises 9.6 DIP around the dragged icon, and the total width grows by 10.08 DIP.
		Assert.Equal(0, normal.GetPixel(80, 48).Alpha);
		Assert.True(dragged.GetPixel(80, 48).Alpha > 0);
		Assert.Equal(0, normal.GetPixel(45, 80).Alpha);
		Assert.True(dragged.GetPixel(45, 80).Alpha > 0);
	}
}
