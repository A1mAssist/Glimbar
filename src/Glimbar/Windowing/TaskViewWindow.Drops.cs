using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class TaskViewWindow
{
	private void PrepareSnapBar()
	{
		_snap = new TaskViewSnapBar(_controls.Theme, _buttonTemplate, zone =>
		{
			if (_tiles.Count > 0) _session.Drop(_tiles[_selected].Source, new(this, null, zone));
			else Report(Translate("Drag a window here from another display."));
		});
		_pager.Children.Insert(0, new Viewbox { Child = _snap, Stretch = Stretch.Uniform,
			StretchDirection = StretchDirection.DownOnly, MaxWidth = Math.Max(1, _size.Width - 285) });
	}

	internal Point? LocalPoint(Point screen) => TaskViewLayout.LocalPoint(screen, _monitor.Bounds, _scale);

	internal MonitorInfo? CurrentMonitor()
	{
		var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		return Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromInfo(_monitor), ref monitor) &&
			monitor.Bounds.Equals(_monitor.Bounds) ? monitor : null;
	}

	internal TaskViewDrop? PreviewDropTarget(TaskViewSource source, Point point, bool acrossDisplays)
	{
		// Keep the original tile and its mouse capture in place. Only the small drag image moves.
		double ratio = 168 / Math.Max(source.Frame.Width, source.Frame.Height);
		if (_ghost == null)
		{
			var frame = new Rect(0, 0, source.Frame.Width * ratio, source.Frame.Height * ratio);
			_ghost = new TaskViewTile(_controls, source, frame, _reduce, _hitTemplate, _buttonTemplate, () => { }, _ => { })
				{ IsHitTestVisible = false };
			Panel.SetZIndex(_ghost, 1);
			_canvas.Children.Add(_ghost);
		}
		var cursor = new Point(Math.Clamp(point.X, 90, Math.Max(90, _size.Width - 90)), point.Y);
		if (point.Y > _size.Height - 200) cursor.Y -= source.Frame.Height * ratio + 30;
		_ghost.Draw(_hwnd, _scale, 1, 0, cursor);
		Guid? desktop = _header.DropTarget(point.Y <= TaskViewLayout.Header ? _canvas.TranslatePoint(point, _header) : null);
		var zone = _snap?.DropTarget(point.Y >= _size.Height - 60 ? _canvas.TranslatePoint(point, _snap) : null,
			TaskViewZone.Edge(point, _size));
		bool move = acrossDisplays && point.Y > TaskViewLayout.Header && point.Y < _size.Height - 60;
		_status.Text = zone is { } slot ? Translate(slot.Label) : move ? Translate("Move to this display") :
			Translate(point.Y < TaskViewLayout.Header && _header.CanMove ? "Drag a window to another desktop" : "Drag to a zone");
		return desktop != null || zone != null || move ? new(this, desktop, zone) : null;
	}

	internal void ClearDrop()
	{
		if (_ghost == null) return;
		_canvas.Children.Remove(_ghost);
		_ghost.Dispose();
		_ghost = null;
		_snap?.DropTarget(null);
		_header.DropTarget(null);
		RefreshPager();
	}
}
