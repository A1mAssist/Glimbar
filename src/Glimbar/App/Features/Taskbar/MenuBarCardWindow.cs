using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using Rectangle = System.Drawing.Rectangle;

namespace Glimbar.App.Features.Taskbar;

// One transparent host for the open menu. Moving the rounded viewport rather than
// the HWND avoids focus churn and a desktop-sized layered window on every frame.
internal sealed class MenuBarCardWindow
{
	private readonly Window _window;
	private readonly Canvas _surface = new();
	private readonly MenuBarCardMotion _motion = new();
	private TrayCardView? _outgoing;
	private readonly Func<bool> _reduceMotion;
	private readonly Func<bool> _highContrast;
	private GlassBackdropUnderlay? _glass;
	private readonly bool _supportsGlass = GlassBackdropUnderlay.IsSupported;
	private int _blur = -1;
	private readonly Rectangle _area;
	private Rectangle _host;
	private readonly IslandSide _side;
	private bool Vertical => _side is IslandSide.Left or IslandSide.Right;
	private int AlongStart => Vertical ? _area.Top : _area.Left;
	private int Center(SKRectI slot) => Vertical ? slot.MidY : slot.MidX;
	private readonly double _dpi, _unit;
	private readonly int _edge, _inset;
	private SKRectI _island;
	private nint _previousForeground;
	private nint _handle;
	private float _speed;
	private long _startedAt;
	private TimeSpan? _lastRenderTime;
	private double _lastChecked;
	private int _buttons = Buttons();
	private bool _escape = Win32NativeApi.GetAsyncKeyState(27) < 0;
	internal SKRectI? Anchor { get; private set; }
	internal TrayCardView? View { get; private set; }
	internal ThemePalette? Theme { get; private set; }
	internal IslandSide Side => _side;
	internal Func<int, int, bool>? IsSiblingOpener { get; init; }
	private bool Snap => _reduceMotion() || !SystemParameters.ClientAreaAnimation;

	internal MenuBarCardWindow(Window window, SKRectI slot, Func<bool> reduceMotion, Func<bool> highContrast, IslandSide side = IslandSide.Top)
	{
		_window = window;
		_reduceMotion = reduceMotion;
		_highContrast = highContrast;
		_side = side;
		_edge = Edge(slot);
		_area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(slot.MidX, slot.MidY)).Bounds;
		var monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint { X = slot.MidX, Y = slot.MidY }, 2u);
		_dpi = Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi != 0 ? dpi / 96.0 : 1;
		_inset = (int)Math.Round(8 * _dpi);
		_unit = ContentScale(_area, side, _edge, _inset, _dpi);
		_surface.RenderTransform = new ScaleTransform(_unit / _dpi, _unit / _dpi);
		window.Content = _surface;
		window.Closed += (_, _) =>
		{
			StopAnimating();
			_glass?.Dispose();
			ReleaseView();
		};
	}

	private int Edge(SKRectI slot) => _side switch
	{
		IslandSide.Bottom => slot.Top,
		IslandSide.Left => slot.Right,
		IslandSide.Right => slot.Left,
		_ => slot.Bottom
	};

	internal static double ContentScale(Rectangle area, IslandSide side, int edge, int gap, double dpi)
	{
		int width = side switch { IslandSide.Left => area.Right - edge - gap, IslandSide.Right => edge - area.Left - gap, _ => area.Width };
		int height = side switch { IslandSide.Top => area.Bottom - edge - gap, IslandSide.Bottom => edge - area.Top - gap, _ => area.Height };
		return Math.Min(dpi, Math.Min((width - 2 * gap) / 352.0, (height - 2 * gap) / 580.0));
	}

	internal bool OnSameDisplay(SKRectI slot)
	{
		if (Edge(slot) != _edge || !_area.Contains(slot.MidX, slot.MidY) ||
			System.Windows.Forms.Screen.FromPoint(new(slot.MidX, slot.MidY)).Bounds != _area) return false;
		var monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint { X = slot.MidX, Y = slot.MidY }, 2u);
		return Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0 || dpi == 0 || dpi / 96.0 == _dpi;
	}

	internal void Reanchor(SKRectI? slot, NativeRect? island)
	{
		if (!Anchor.HasValue || View == null) return;
		if (slot is not { } next) { Dismiss(); return; }
		var bounds = island is { } b && b.Bottom > _edge ? new SKRectI(b.Left, b.Top, b.Right, b.Bottom) : default;
		if (next == Anchor && bounds == _island) return;
		if (!OnSameDisplay(next)) { Dismiss(); return; }
		Anchor = next;
		_island = bounds;
		Target(View.DesiredSize.Height);
	}

	internal void Show(SKRectI slot, ThemePalette theme, TrayCardView view, float animationSpeed)
	{
		if (Anchor == null)
		{
			_previousForeground = Win32NativeApi.GetForegroundWindow();
			_buttons = Buttons();
			_escape = Win32NativeApi.GetAsyncKeyState(27) < 0;
			_lastChecked = 0;
		}
		_speed = animationSpeed > 0 ? animationSpeed : 1;
		var previous = Anchor;
		Anchor = slot;
		Theme = theme;
		if (View != view)
		{
			if (previous is { } old && !Snap)
			{
				ReleaseView(keepContent: true);
				_motion.SwitchContent(Center(slot) > Center(old));
			}
			else ReleaseView();
			View = view;
			if (!_window.IsVisible) view.SetFrame(0, 0, 0, 0);
			_surface.Children.Insert(0, view);
			view.Measure(new Size(view.Width, double.PositiveInfinity));
			view.SizeChanged += SizeChanged;
		}
		Target(view.DesiredSize.Height);
	}

	// The spring travels along the strip and inward from its edge. Only the origin
	// changes with the edge; text, controls and the glass mask stay upright.
	internal static (double X, double Y) Position(IslandSide side, int edge, double along, double inward, double width, double height) => side switch
	{
		IslandSide.Bottom => (along, edge - inward - height),
		IslandSide.Left => (edge + inward, along),
		IslandSide.Right => (edge - inward - width, along),
		_ => (along, edge + inward)
	};

	private void EnsureHost(int along, int drop, int width, int height)
	{
		// Fit the destination plus room for the far shadow and spring overshoot, not every possible page.
		if (Vertical) width = Math.Max(width, (int)Math.Ceiling(352 * _unit));
		else height += _inset;
		var (x, y) = Position(_side, _edge, along, _inset + drop, width, height);
		var target = new Rectangle((int)x, (int)y, width, height);
		target.Inflate(_inset, _inset);
		target.Intersect(_area);
		if (_host.Contains(target)) return;
		// Leave a little travel along the strip for dock magnification. Never extend
		// over the opener itself, even with a transparent window.
		target.Inflate(Vertical ? 0 : _inset, Vertical ? _inset : 0);
		target.Intersect(_area);
		_host = _host.IsEmpty ? target : Rectangle.Union(_host, target);
		_window.Width = Math.Ceiling(_host.Width / _dpi);
		_window.Height = Math.Ceiling(_host.Height / _dpi);
		if (!_window.IsVisible)
		{
			_window.Left = _host.Left / _dpi;
			_window.Top = _host.Top / _dpi;
			_window.Show();
			_handle = new WindowInteropHelper(_window).Handle;
			RefreshCaptureExclusion();
		}
		Win32NativeApi.SetWindowPos(_handle, 0, _host.Left, _host.Top, 0, 0, 21u);
	}

	internal void RefreshCaptureExclusion()
	{
		CaptureExclusionState.ApplyWindowDisplayAffinity(_handle);
		_glass?.SyncCaptureExclusion(_handle);
	}

	private int RequestedBlur => _supportsGlass && !SystemParameters.HighContrast && !_highContrast() && GlassBackdropUnderlay.UseSystemBlur()
		? DisplayColorFilter.GlassBlurPercent : -1;

	private void UpdateBackdrop(TrayCardView view, double left, double top)
	{
		// One underlay for the host, even while the old and new pages share its viewport.
		if (_handle == 0) return;
		int blur = RequestedBlur;
		if (blur >= 0 && _blur < 0)
		{
			_glass = GlassBackdropUnderlay.TryCreate(_handle);
			_glass?.SyncCaptureExclusion(_handle);
		}
		else if (blur < 0 && _glass != null)
		{
			_glass.Dispose();
			_glass = null;
		}
		_blur = blur;
		if (_glass != null)
		{
			_glass.SetBounds(_host.Left, _host.Top, (int)Math.Round(_window.Width * _dpi), (int)Math.Round(_window.Height * _dpi));
			_glass.UpdateShapes([view.BackdropShape(left, top, _unit)]);
		}
		view.SetMenuGlass(_glass != null);
	}

	private void ReleaseView(bool keepContent = false)
	{
		RemoveOutgoing();
		if (View is not { } view) return;
		view.SizeChanged -= SizeChanged;
		view.Release();
		if (keepContent) _outgoing = view;
		else _surface.Children.Remove(view);
		View = null;
	}

	private void RemoveOutgoing()
	{
		if (_outgoing == null) return;
		_surface.Children.Remove(_outgoing);
		_outgoing = null;
	}

	private void SizeChanged(object sender, SizeChangedEventArgs e)
	{
		if (Anchor.HasValue) Target(e.NewSize.Height);
		else Apply();
	}

	private void Target(double height)
	{
		if (View is not { } view || Anchor is not { } slot) return;
		int width = (int)Math.Round(view.Width * _unit);
		int pixels = (int)Math.Ceiling(height * _unit);
		if (Placement(_area, slot, _island, width, pixels, _inset, _side) is not { } target) { Dismiss(); return; }
		EnsureHost(target.Along, target.Drop, width, pixels);
		_motion.Open((target.Along - AlongStart) / _unit, view.Width, height, (Center(slot) - AlongStart) / _unit, Snap, target.Drop / _unit);
		Apply();
	}

	internal static (int Along, int Drop)? Placement(Rectangle area, SKRectI slot, SKRectI island, int width, int height, int gap, IslandSide side = IslandSide.Top)
	{
		if (side is IslandSide.Left or IslandSide.Right)
			return (TrayCardPolicy.Left(slot.MidY, height, area.Top + gap, area.Bottom - gap), 0);
		int left = TrayCardPolicy.Left(slot.MidX, width, area.Left + gap, area.Right - gap);
		if (side != IslandSide.Top || island.IsEmpty || island.Bottom <= slot.Bottom || island.Top >= slot.Bottom + height + 2 * gap ||
			left >= island.Right + gap || left + width <= island.Left - gap) return (left, 0);
		// Stay beside the island first. Only move down when neither the card nor its icon can fit alongside.
		if (slot.MidX >= island.Right && island.Right + width + 2 * gap <= area.Right) return (island.Right + gap, 0);
		if (slot.MidX <= island.Left && island.Left - width - 2 * gap >= area.Left) return (island.Left - gap - width, 0);
		if (island.Bottom + height + 2 * gap <= area.Bottom) return (left, island.Bottom - slot.Bottom);
		return null;
	}

	internal void Dismiss()
	{
		if (Anchor == null) return;
		Anchor = null;
		// A click during the closing spring starts a new wallpaper sampling session.
		Theme = null;
		_motion.Close(Snap);
		Apply();
	}

	private (double X, double Y) CurrentPosition() => Position(_side, _edge,
		AlongStart + _motion.Left * _unit, _inset + _motion.Drop * _unit, _motion.Width * _unit, _motion.Height * _unit);

	private void Apply()
	{
		if (View is not { } view) return;
		var (x, y) = CurrentPosition();
		double left = (x - _host.Left) / _unit, top = (y - _host.Top) / _unit;
		view.IsHitTestVisible = Anchor.HasValue && _motion.Reveal > 0;
		view.SetFrame(_motion.Width, _motion.Height, _motion.Reveal, _motion.Shift, left, top);
		UpdateBackdrop(view, left, top);
		if (_outgoing != null)
		{
			if (_motion.OutgoingReveal == 0) RemoveOutgoing();
			else _outgoing.SetFrame(_motion.Width, _motion.Height, _motion.OutgoingReveal, _motion.OutgoingShift, left, top);
		}
		if (_motion.IsSettled)
		{
			StopAnimating();
			if (Anchor == null)
			{
				// Keep just the native host and backdrop warm; hidden cards own no timers or subscriptions.
				_glass?.Hide();
				_window.Hide();
				ReleaseView();
				_host = default;
				_island = default;
			}
		}
		else if (_startedAt == 0)
		{
			_startedAt = Stopwatch.GetTimestamp();
			CompositionTarget.Rendering += Render;
		}
	}

	private void Render(object? sender, EventArgs args)
	{
		var time = ((RenderingEventArgs)args).RenderingTime;
		if (_lastRenderTime == time) return;
		var elapsed = _lastRenderTime is { } last ? time - last : Stopwatch.GetElapsedTime(_startedAt);
		_lastRenderTime = time;
		_motion.Step((float)Math.Max(elapsed.TotalSeconds, 0) * _speed);
		Apply();
	}

	private void StopAnimating()
	{
		if (_startedAt == 0) return;
		CompositionTarget.Rendering -= Render;
		_startedAt = 0;
		_lastRenderTime = null;
	}

	private static int Buttons() => (Win32NativeApi.GetAsyncKeyState(1) < 0 ? 1 : 0) |
		(Win32NativeApi.GetAsyncKeyState(2) < 0 ? 2 : 0) | (Win32NativeApi.GetAsyncKeyState(4) < 0 ? 4 : 0);

	// Reuse the taskbar's input tick. A menu opened without activation still has to
	// respect Escape and presses on the desktop, including transparent host pixels.
	internal void CheckDismiss(double now)
	{
		if (Anchor is not { } slot || now - _lastChecked < .016) return;
		_lastChecked = now;
		if (_motion.IsSettled && _blur != RequestedBlur) Apply();
		int buttons = Buttons();
		int pressed = buttons & ~_buttons;
		_buttons = buttons;
		bool escape = Win32NativeApi.GetAsyncKeyState(27) < 0;
		bool cancel = escape && !_escape;
		_escape = escape;
		var foreground = Win32NativeApi.GetForegroundWindow();
		if (cancel || foreground != 0 && foreground != _previousForeground && foreground != _handle)
		{
			Dismiss();
			return;
		}
		if (pressed == 0 || _window.IsMouseCaptureWithin || !Win32NativeApi.GetCursorPos(out var cursor)) return;
		var (x, y) = CurrentPosition();
		if (cursor.X >= x && cursor.Y >= y && cursor.X < x + _motion.Width * _unit && cursor.Y < y + _motion.Height * _unit) return;
		// The release toggles/switches the page. Starting a close spring on press
		// would make every transition between two tray controls dip toward the bar.
		if (pressed == 1 && (slot.Contains(cursor.X, cursor.Y) || IsSiblingOpener?.Invoke(cursor.X, cursor.Y) == true)) return;
		Dismiss();
	}
}
