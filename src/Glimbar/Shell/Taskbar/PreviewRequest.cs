using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Taskbar;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal record struct PreviewRequest
{
	public string Key { get; set; }

	public NativeRect Screen { get; set; }

	public float Scale { get; set; }

	public PreviewSide Side { get; set; }

	public int Centre { get; set; }

	public int Near { get; set; }

	public int BarEdge { get; set; }

	public IReadOnlyList<PreviewWindow> Windows { get; set; }

	public SKImage? Icon { get; set; }

	public SKImage? LargeIcon { get; set; }

	public bool RightToLeft { get; set; }

	public PreviewMediaControls? MediaControls { get; set; }

	public bool HasMediaToolbar => MediaControls.HasValue;

	public PreviewRequest(string key, NativeRect screen, float scale, PreviewSide side, int centre, int near, int barEdge, IReadOnlyList<PreviewWindow> windows, SKImage? icon, SKImage? largeIcon, bool rightToLeft, PreviewMediaControls? mediaControls = null)
	{
		this.Key = key;
		this.Screen = screen;
		this.Scale = scale;
		this.Side = side;
		this.Centre = centre;
		this.Near = near;
		this.BarEdge = barEdge;
		this.Windows = windows;
		this.Icon = icon;
		this.LargeIcon = largeIcon;
		this.RightToLeft = rightToLeft;
		this.MediaControls = mediaControls;
	}

	public void Deconstruct(
		out string key,
		out NativeRect screen,
		out float scale,
		out PreviewSide side,
		out int centre,
		out int near,
		out int barEdge,
		out IReadOnlyList<PreviewWindow> windows,
		out SKImage? icon,
		out SKImage? largeIcon,
		out bool rightToLeft)
	{
		key = Key;
		screen = Screen;
		scale = Scale;
		side = Side;
		centre = Centre;
		near = Near;
		barEdge = BarEdge;
		windows = Windows;
		icon = Icon;
		largeIcon = LargeIcon;
		rightToLeft = RightToLeft;
	}
}
