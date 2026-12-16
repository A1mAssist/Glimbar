using System.Collections.Generic;
using Glimbar.Core.Common;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public record struct TaskbarPointer
{
	// Keep the original positional properties independent of the mutable rendering state.
	public int hover { get; set; }
	public int pressed { get; set; }
	public string? inputText { get; set; }
	public float labelX { get; set; }

	public int Hover { get; set; }

	public int Pressed { get; set; }

	public string? Label { get; set; }

	public float LabelX { get; set; }

	public TaskbarPointer(int hover, int pressed, string? label, float labelX)
	{
		this.hover = Hover = hover;
		this.pressed = Pressed = pressed;
		inputText = Label = label;
		this.labelX = LabelX = labelX;
	}

	public static readonly TaskbarPointer None = new TaskbarPointer(-1, -1, null, 0f);

	public int Dragged { get; set; } = -1;

	public IReadOnlyDictionary<int, float>? Moved { get; set; } = null;

	public DockSwell? Swell { get; set; } = null;

	public DockSwell? DragSwell { get; set; } = null;

	public bool PullsOff { get; set; } = false;

	public float DraggedScale { get; set; } = 1f;

	public string? DraggedTrayKey { get; set; }
	public int DraggedTraySlot { get; set; } = -1;
	public SKPoint DragPoint { get; set; }
	public bool TrayHideTarget { get; set; }
	public float? TrayInsertX { get; set; }

	public void Deconstruct(out int hover, out int pressed, out string? label, out float labelX)
	{
		hover = Hover;
		pressed = Pressed;
		label = Label;
		labelX = LabelX;
	}
}
