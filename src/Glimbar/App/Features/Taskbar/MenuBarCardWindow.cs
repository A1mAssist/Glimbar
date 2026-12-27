using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;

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
	private readonly System.Drawing.Rectangle _area;
	private readonly double _dpi, _unit;
	private readonly int _top, _inset;
	private SKRectI _island;
	private readonly nint _previousForeground = Win32NativeApi.GetForegroundWindow();
	private nint _handle;
	private int _origin, _right;
	private float _speed;
	private long _lastFrame;
	private double _lastChecked;
	private int _buttons = Buttons();
	private bool _escape = Win32NativeApi.GetAsyncKeyState(27) < 0;
	internal SKRectI? Anchor { get; private set; }
	internal TrayCardView? View { get; private set; }
	internal ThemePalette? Theme { get; private set; }
	private bool Snap => _reduceMotion() || !SystemParameters.ClientAreaAnimation;

	internal MenuBarCardWindow(Window window, SKRectI slot, Func<bool> reduceMotion, Func<bool> highContrast)
	{
		_window = window;
		_reduceMotion = reduceMotion;
		_highContrast = highContrast;
		_top = slot.Bottom;
		_area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(slot.MidX, slot.MidY)).Bounds;
		var monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint { X = slot.MidX, Y = slot.MidY }, 2u);
		_dpi = Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi != 0 ? dpi / 96.0 : 1;
		_inset = (int)Math.Round(8 * _dpi);
		_origin = _area.Right;
		_right = _area.Left;
		_unit = Math.Min(_dpi, Math.Min((_area.Width - 2 * _inset) / 352.0, (_area.Bottom - _top - 3 * _inset) / 580.0));
		_surface.RenderTransform = new ScaleTransform(_unit / _dpi, _unit / _dpi);
		window.Content = _surface;
		window.Height = Math.Ceiling((580 * _unit + 3 * _inset) / _dpi);
		window.Top = _top / _dpi;
		window.Closed += (_, _) =>
		{
			StopAnimating();
			_glass?.Dispose();
			ReleaseView();
		};
	}

	internal bool OnSameDisplay(SKRectI slot) => slot.Bottom == _top && _area.Contains(slot.MidX, slot.MidY);

	internal void Reanchor(SKRectI? slot, NativeRect? island)
	{
		if (!Anchor.HasValue || View == null) return;
		if (slot is not { } next || !OnSameDisplay(next)) { Dismiss(); return; }
		var bounds = island is { } b && b.Bottom > _top ? new SKRectI(b.Left, b.Top, b.Right, b.Bottom) : default;
		if (next == Anchor && bounds == _island) return;
		Anchor = next;
		_island = bounds;
		Target(View.DesiredSize.Height);
	}

	internal void Show(SKRectI slot, ThemePalette theme, TrayCardView view, float animationSpeed)
	{
		_speed = animationSpeed > 0 ? animationSpeed : 1;
		var previous = Anchor;
		Anchor = slot;
		Theme = theme;
		if (View != view)
		{
			if (previous is { } old && !Snap)
			{
				ReleaseView(keepContent: true);
				_motion.SwitchContent(slot.MidX > old.MidX);
			}
			else ReleaseView();
			View = view;
			_surface.Children.Insert(0, view);
			view.Measure(new Size(view.Width, double.PositiveInfinity));
			view.SizeChanged += SizeChanged;
		}
		Target(view.DesiredSize.Height);
	}

	private void EnsureHost(int x, int drop, int width, int height)
	{
		double required = Math.Ceiling((drop + height + 3 * _inset) / _dpi);
		if (required > _window.Height) _window.Height = required;
		int left = Math.Min(_origin, Math.Max(_area.Left, x - 2 * _inset));
		int right = Math.Max(_right, Math.Min(_area.Right, x + width + 2 * _inset));
		if (left < _origin || right > _right)
		{
			_origin = left;
			_right = right;
			_window.Width = Math.Ceiling((right - left) / _dpi);
			_window.Left = left / _dpi;
			if (!_window.IsVisible)
			{
				_window.Show();
				_handle = new WindowInteropHelper(_window).Handle;
				RefreshCaptureExclusion();
			}
			Win32NativeApi.SetWindowPos(_handle, 0, left, _top, 0, 0, 21u);
		}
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
			_glass.SetBounds(_origin, _top, (int)Math.Round(_window.Width * _dpi), (int)Math.Round(_window.Height * _dpi));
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
		if (Placement(_area, slot, _island, width, pixels, _inset) is not { } target) { Dismiss(); return; }
		EnsureHost(target.Left, target.Drop, width, pixels);
		_motion.Open((target.Left - _area.Left) / _unit, view.Width, height, (slot.MidX - _area.Left) / _unit, Snap, target.Drop / _unit);
		Apply();
	}

	internal static (int Left, int Drop)? Placement(System.Drawing.Rectangle area, SKRectI slot, SKRectI island, int width, int height, int gap)
	{
		int left = TrayCardPolicy.Left(slot.MidX, width, area.Left + gap, area.Right - gap);
		if (island.IsEmpty || island.Bottom <= slot.Bottom || island.Top >= slot.Bottom + height + 2 * gap ||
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

	private void Apply()
	{
		if (View is not { } view) return;
		double left = _motion.Left - (_origin - _area.Left) / _unit;
		double top = _inset / _unit + _motion.Drop;
		view.IsHitTestVisible = Anchor.HasValue && _motion.Reveal > 0;
		Canvas.SetLeft(view, left);
		Canvas.SetTop(view, top);
		view.SetFrame(_motion.Width, _motion.Height, _motion.Reveal, _motion.Shift);
		UpdateBackdrop(view, left, top);
		if (_outgoing != null)
		{
			if (_motion.OutgoingReveal == 0) RemoveOutgoing();
			else
			{
				Canvas.SetLeft(_outgoing, left);
				Canvas.SetTop(_outgoing, top);
				_outgoing.SetFrame(_motion.Width, _motion.Height, _motion.OutgoingReveal, _motion.OutgoingShift);
			}
		}
		if (_motion.IsSettled)
		{
			StopAnimating();
			if (Anchor == null) _window.Close();
		}
		else if (_lastFrame == 0)
		{
			_lastFrame = Stopwatch.GetTimestamp();
			CompositionTarget.Rendering += Render;
		}
	}

	private void Render(object? sender, EventArgs args)
	{
		long now = Stopwatch.GetTimestamp();
		_motion.Step((float)Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds * _speed);
		_lastFrame = now;
		Apply();
	}

	private void StopAnimating()
	{
		if (_lastFrame == 0) return;
		CompositionTarget.Rendering -= Render;
		_lastFrame = 0;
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
		bool pressed = (buttons & ~_buttons) != 0;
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
		if (!pressed || _window.IsMouseCaptureWithin || !Win32NativeApi.GetCursorPos(out var cursor) || slot.Contains(cursor.X, cursor.Y)) return;
		double x = (cursor.X - _area.Left) / _unit - _motion.Left, y = (cursor.Y - _top - _inset) / _unit - _motion.Drop;
		if (x < 0 || y < 0 || x >= _motion.Width || y >= _motion.Height) Dismiss();
	}
}
