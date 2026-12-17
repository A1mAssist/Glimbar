using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const double SettingsWindowOpenDurationMs = 240.0;
	private const double SettingsWindowCloseDurationMs = 170.0;
	private const double SettingsWindowMinimizeDurationMs = 150.0;
	private const double SettingsWindowRestoreDurationMs = 210.0;
	private const double SettingsWindowOpenScale = 0.965;
	private const double SettingsWindowOpenOffset = 10.0;
	private const double SettingsWindowCloseScaleFactor = 0.975;
	private const double SettingsWindowCloseOffset = 8.0;
	private const double SettingsWindowMinimizedScaleFactor = 0.94;
	private const double SettingsWindowMinimizedOffset = 12.0;
	private const int WmSysCommand = 0x0112;
	private const int ScMinimize = 0xF020;
	private const double SettingsWindowShadowMargin = 10.0;

	private sealed class SettingsWindowSurface
	{
		public SettingsWindowSurface(Window window, FrameworkElement root)
		{
			Window = window;
			Root = root;
			Scale = new ScaleTransform(1.0, 1.0);
			Offset = new TranslateTransform(0.0, 0.0);
			LastWindowState = window.WindowState;
			root.RenderTransformOrigin = new Point(0.5, 0.5);
			root.RenderTransform = new TransformGroup
			{
				Children = { Scale, Offset }
			};
		}

		public Window Window { get; }

		public FrameworkElement Root { get; }

		public ScaleTransform Scale { get; }

		public TranslateTransform Offset { get; }

		public int Generation;

		public bool Closing;

		public bool Minimizing;

		public bool SuppressStateAnimation;

		public WindowState LastWindowState;

		public BitmapCache CreateCache() => new() { SnapsToDevicePixels = true };
	}

	private static SettingsWindowSurface? _settingsWindowSurface;
	private static bool _skipSettingsCloseAnimation;
	private static bool _suppressSettingsMinimizeCommand;

	private static SettingsWindowSurface? GetSettingsWindowSurface(Window window)
	{
		if (_settingsWindowSurface is { } existing)
		{
			if (ReferenceEquals(existing.Window, window))
				return existing;
			existing.Generation++;
			existing.Closing = false;
		}
		if (window.Content is not FrameworkElement root)
			return null;
		var surface = new SettingsWindowSurface(window, root);
		_settingsWindowSurface = surface;
		return surface;
	}

	private static void ClearSettingsSurfaceAnimations(SettingsWindowSurface surface)
	{
		surface.Root.BeginAnimation(UIElement.OpacityProperty, null);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
		surface.Offset.BeginAnimation(TranslateTransform.YProperty, null);
	}

	private static void SettleSettingsWindowSurface(SettingsWindowSurface surface)
	{
		surface.Root.Opacity = 1.0;
		surface.Scale.ScaleX = 1.0;
		surface.Scale.ScaleY = 1.0;
		surface.Offset.X = 0.0;
		surface.Offset.Y = 0.0;
		surface.Root.IsHitTestVisible = true;
		ClearSettingsSurfaceAnimations(surface);
		surface.Root.CacheMode = null;
		if (surface.Window.WindowState == WindowState.Normal)
			surface.Root.Margin = new Thickness(SettingsWindowShadowMargin);
	}

	private static void SetSettingsSurfaceStart(SettingsWindowSurface surface,
		double opacity, double scale, double offset)
	{
		ClearSettingsSurfaceAnimations(surface);
		surface.Root.Opacity = opacity;
		surface.Scale.ScaleX = scale;
		surface.Scale.ScaleY = scale;
		surface.Offset.X = 0.0;
		surface.Offset.Y = offset;
		surface.Root.CacheMode = surface.CreateCache();
	}

	private static (double Opacity, double Scale, double Offset) StopSettingsSurfaceAnimationsAtCurrent(SettingsWindowSurface surface)
	{
		double opacity = surface.Root.Opacity;
		double scale = surface.Scale.ScaleX;
		double offset = surface.Offset.Y;
		ClearSettingsSurfaceAnimations(surface);
		surface.Root.Opacity = opacity;
		surface.Scale.ScaleX = scale;
		surface.Scale.ScaleY = scale;
		surface.Offset.X = 0.0;
		surface.Offset.Y = offset;
		return (opacity, scale, offset);
	}

	private static void ResetSettingsWindowTransition()
	{
		if (_settingsWindowSurface is { } surface)
		{
			surface.Generation++;
			surface.Closing = false;
			surface.Minimizing = false;
			surface.SuppressStateAnimation = false;
			surface.LastWindowState = surface.Window.WindowState;
			SettleSettingsWindowSurface(surface);
		}
		_settingsWindowSurface = null;
	}

	private static void AbandonSettingsWindowTransition(Window window)
	{
		if (_settingsWindowSurface is not { } surface || !ReferenceEquals(surface.Window, window))
			return;
		surface.Generation++;
		surface.Closing = false;
		surface.Minimizing = false;
		_settingsWindowSurface = null;
	}

	private static SettingsWindowSurface? PrepareSettingsWindowOpen(Window window, bool animate)
	{
		SettingsWindowSurface? surface = GetSettingsWindowSurface(window);
		if (surface == null)
			return null;

		double duration = animate ? GetSettingsElementDurationMs(SettingsWindowOpenDurationMs) : 0.0;
		if (duration <= 0.0 || window.WindowState == WindowState.Minimized)
		{
			surface.Generation++;
			surface.Closing = false;
			surface.Minimizing = false;
			surface.LastWindowState = window.WindowState;
			SettleSettingsWindowSurface(surface);
			return null;
		}

		surface.Generation++;
		surface.Closing = false;
		surface.Minimizing = false;
		surface.LastWindowState = window.WindowState;
		bool normal = window.WindowState == WindowState.Normal;
		SetSettingsSurfaceStart(surface, 0.0, normal ? SettingsWindowOpenScale : 0.985,
			normal ? SettingsWindowOpenOffset : 0.0);
		surface.Root.IsHitTestVisible = true;
		return surface;
	}

	private static void StartSettingsWindowOpen(Window window, SettingsWindowSurface surface)
	{
		int generation = surface.Generation;
		bool started = false;
		var fallback = new DispatcherTimer(DispatcherPriority.Loaded, window.Dispatcher)
		{
			Interval = TimeSpan.FromMilliseconds(250.0)
		};
		void Start()
		{
			if (started)
				return;
			started = true;
			CompositionTarget.Rendering -= OnRendering;
			fallback.Stop();
			if (!ReferenceEquals(_settingsWindowSurface, surface) ||
				!ReferenceEquals(surface.Window, window) ||
				surface.Generation != generation ||
				surface.Closing ||
				!window.IsVisible)
				return;
			AnimateSettingsWindowOpen(surface, generation);
		}
		void OnRendering(object? sender, EventArgs args) => Start();
		// Start after the first presentation frame: the card is already fully built there,
		// so the whole animation duration stays visible instead of being consumed by layout.
		CompositionTarget.Rendering += OnRendering;
		fallback.Tick += (_, _) => Start();
		fallback.Start();
	}

	private static void AnimateSettingsWindowOpen(SettingsWindowSurface surface, int generation)
	{
		double durationMs = GetSettingsElementDurationMs(SettingsWindowOpenDurationMs);
		PlaySettingsWindowOpenAnimation(surface, generation, durationMs);
	}

	private static void PlaySettingsWindowOpenAnimation(SettingsWindowSurface surface, int generation,
		double durationMs, (double Opacity, double Scale, double Offset)? start = null)
	{
		if (durationMs <= 0.0)
		{
			SettleSettingsWindowSurface(surface);
			return;
		}

		double fromOpacity = start?.Opacity ?? surface.Root.Opacity;
		double fromScale = start?.Scale ?? surface.Scale.ScaleX;
		double fromOffset = start?.Offset ?? surface.Offset.Y;
		var duration = TimeSpan.FromMilliseconds(durationMs);
		var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
		var opacity = new DoubleAnimation(fromOpacity, 1.0, duration) { EasingFunction = ease };
		var scaleX = new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease };
		var scaleY = new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease };
		var offset = new DoubleAnimation(fromOffset, 0.0, duration) { EasingFunction = ease };
		opacity.Completed += (_, _) =>
		{
			if (!ReferenceEquals(_settingsWindowSurface, surface) ||
				surface.Generation != generation ||
				surface.Closing)
				return;
			SettleSettingsWindowSurface(surface);
		};
		surface.Root.BeginAnimation(UIElement.OpacityProperty, opacity);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
		surface.Offset.BeginAnimation(TranslateTransform.YProperty, offset);
	}

	private static bool ResumeClosingSettingsWindow(Window window)
	{
		if (_settingsWindow != window ||
			_settingsWindowSurface is not { Closing: true } surface ||
			!ReferenceEquals(surface.Window, window))
			return false;

		double durationMs = GetSettingsElementDurationMs(SettingsWindowOpenDurationMs * 0.85);
		if (durationMs <= 0.0)
		{
			CancelClosingSettingsWindow(window);
			return true;
		}

		surface.Closing = false;
		surface.Minimizing = false;
		int generation = ++surface.Generation;
		var start = StopSettingsSurfaceAnimationsAtCurrent(surface);
		surface.Root.IsHitTestVisible = true;
		PlaySettingsWindowOpenAnimation(surface, generation, durationMs, start);
		return true;
	}

	private static void CancelClosingSettingsWindow(Window window)
	{
		if (_settingsWindowSurface is not { Closing: true } surface || !ReferenceEquals(surface.Window, window))
			return;
		surface.Generation++;
		surface.Closing = false;
		surface.Minimizing = false;
		SettleSettingsWindowSurface(surface);
	}

	private static bool IsSettingsWindowClosing(Window window) =>
		_settingsWindowSurface is { Closing: true } surface && ReferenceEquals(surface.Window, window);

	private static void InstallSettingsWindowHook(Window window)
	{
		if (PresentationSource.FromVisual(window) is not HwndSource source)
			return;
		source.AddHook(SettingsWindowMessageHook);
	}

	private static nint SettingsWindowMessageHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg != WmSysCommand ||
			_suppressSettingsMinimizeCommand ||
			_settingsWindow is not { IsVisible: true } window)
			return 0;
		int command = (int)wParam & 0xFFF0;
		if (command == ScMinimize && window.WindowState != WindowState.Minimized)
		{
			handled = true;
			window.Dispatcher.BeginInvoke(DispatcherPriority.Input,
				(Action)(() => BeginSettingsWindowMinimize(window)));
		}
		return 0;
	}

	private static void MinimizeSettingsWindow(Window window)
	{
		if (_settingsWindow != window)
		{
			window.WindowState = WindowState.Minimized;
			return;
		}
		BeginSettingsWindowMinimize(window);
	}

	private static void BeginSettingsWindowMinimize(Window window)
	{
		if (_settingsWindow != window || !window.IsVisible || window.WindowState == WindowState.Minimized)
			return;
		if (_settingsWindowSurface is not { } surface)
		{
			window.WindowState = WindowState.Minimized;
			return;
		}
		if (surface.Closing || surface.Minimizing)
			return;

		surface.Minimizing = true;
		int generation = ++surface.Generation;
		double durationMs = GetSettingsElementDurationMs(SettingsWindowMinimizeDurationMs);
		if (durationMs <= 0.0)
		{
			CompleteSettingsWindowMinimize(window, surface, generation, false);
			return;
		}

		surface.Root.IsHitTestVisible = false;
		surface.Root.CacheMode = surface.CreateCache();
		double fromOpacity;
		double fromScale;
		double fromOffset;
		(fromOpacity, fromScale, fromOffset) = StopSettingsSurfaceAnimationsAtCurrent(surface);
		double targetScale = Math.Max(0.5, fromScale * SettingsWindowMinimizedScaleFactor);
		double targetOffset = fromOffset + SettingsWindowMinimizedOffset;
		var duration = TimeSpan.FromMilliseconds(durationMs);
		var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
		var opacity = new DoubleAnimation(fromOpacity, 0.0, duration) { EasingFunction = ease };
		var scaleX = new DoubleAnimation(fromScale, targetScale, duration) { EasingFunction = ease };
		var scaleY = new DoubleAnimation(fromScale, targetScale, duration) { EasingFunction = ease };
		var offset = new DoubleAnimation(fromOffset, targetOffset, duration) { EasingFunction = ease };
		opacity.Completed += (_, _) =>
			CompleteSettingsWindowMinimize(window, surface, generation, true);
		surface.Root.BeginAnimation(UIElement.OpacityProperty, opacity);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
		surface.Offset.BeginAnimation(TranslateTransform.YProperty, offset);
	}

	private static void CompleteSettingsWindowMinimize(Window window, SettingsWindowSurface surface,
		int generation, bool animated)
	{
		if (!ReferenceEquals(_settingsWindowSurface, surface) ||
			surface.Generation != generation ||
			!surface.Minimizing ||
			_settingsWindow != window)
			return;

		surface.Minimizing = false;
		surface.Generation++;
		surface.Root.Opacity = 0.0;
		ClearSettingsSurfaceAnimations(surface);
		surface.Scale.ScaleX = 1.0;
		surface.Scale.ScaleY = 1.0;
		surface.Offset.X = 0.0;
		surface.Offset.Y = 0.0;
		surface.Root.CacheMode = null;
		surface.Root.IsHitTestVisible = true;
		surface.LastWindowState = WindowState.Minimized;
		if (window.WindowState == WindowState.Minimized)
			return;

		surface.SuppressStateAnimation = true;
		_suppressSettingsMinimizeCommand = true;
		try
		{
			window.WindowState = WindowState.Minimized;
		}
		finally
		{
			_suppressSettingsMinimizeCommand = false;
			surface.SuppressStateAnimation = false;
		}
	}

	private static void HandleSettingsWindowStateChanged(Window window)
	{
		if (_settingsWindow != window ||
			_settingsWindowSurface is not { } surface ||
			surface.SuppressStateAnimation ||
			surface.Closing)
			return;

		WindowState state = window.WindowState;
		if (state == WindowState.Minimized)
		{
			surface.Generation++;
			surface.Minimizing = false;
			surface.LastWindowState = state;
			ClearSettingsSurfaceAnimations(surface);
			surface.Root.Opacity = 0.0;
			surface.Scale.ScaleX = 1.0;
			surface.Scale.ScaleY = 1.0;
			surface.Offset.X = 0.0;
			surface.Offset.Y = 0.0;
			surface.Root.CacheMode = null;
			surface.Root.IsHitTestVisible = true;
			return;
		}
		if (state is not (WindowState.Normal or WindowState.Maximized) || !window.IsVisible)
			return;

		bool restoredFromMinimize = surface.LastWindowState == WindowState.Minimized;
		surface.LastWindowState = state;
		surface.Minimizing = false;
		if (!restoredFromMinimize)
		{
			// Maximize and restore switch straight to their final bounds.
			surface.Generation++;
			SettleSettingsWindowSurface(surface);
			return;
		}
		double durationMs = GetSettingsElementDurationMs(SettingsWindowRestoreDurationMs);
		if (durationMs <= 0.0)
		{
			surface.Generation++;
			SettleSettingsWindowSurface(surface);
			return;
		}

		int generation = ++surface.Generation;
		surface.Root.IsHitTestVisible = true;
		double startOpacity = 0.0;
		double startScale = SettingsWindowMinimizedScaleFactor;
		double startOffset = SettingsWindowMinimizedOffset;
		SetSettingsSurfaceStart(surface, startOpacity, startScale, startOffset);
		PlaySettingsWindowOpenAnimation(surface, generation, durationMs,
			(startOpacity, startScale, startOffset));
	}

	private static void HandleSettingsWindowClosing(Window window, ContentControl contentHost, CancelEventArgs closing)
	{
		closing.Cancel = true;
		if (contentHost.Content == null)
			return;

		bool skipAnimation = _skipSettingsCloseAnimation;
		_skipSettingsCloseAnimation = false;
		double durationMs = skipAnimation ? 0.0 : GetSettingsElementDurationMs(SettingsWindowCloseDurationMs);
		SettingsWindowSurface? surface = skipAnimation || durationMs <= 0.0 ||
			window.WindowState == WindowState.Minimized || !window.IsVisible
			? null
			: GetSettingsWindowSurface(window);
		if (surface == null)
		{
			CompleteSettingsWindowClose(window, contentHost, null, 0);
			return;
		}

		surface.Closing = true;
		surface.Minimizing = false;
		int generation = ++surface.Generation;
		surface.Root.IsHitTestVisible = false;
		surface.Root.CacheMode = surface.CreateCache();
		double fromOpacity;
		double fromScale;
		double fromOffset;
		(fromOpacity, fromScale, fromOffset) = StopSettingsSurfaceAnimationsAtCurrent(surface);
		bool normal = window.WindowState == WindowState.Normal;
		double targetScale = normal ? fromScale * SettingsWindowCloseScaleFactor : fromScale * 0.992;
		double targetOffset = normal ? Math.Max(fromOffset, SettingsWindowCloseOffset) : 0.0;

		var duration = TimeSpan.FromMilliseconds(durationMs);
		var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
		var opacity = new DoubleAnimation(fromOpacity, 0.0, duration) { EasingFunction = ease };
		var scaleX = new DoubleAnimation(fromScale, targetScale, duration) { EasingFunction = ease };
		var scaleY = new DoubleAnimation(fromScale, targetScale, duration) { EasingFunction = ease };
		var offset = new DoubleAnimation(fromOffset, targetOffset, duration) { EasingFunction = ease };
		opacity.Completed += (_, _) =>
			CompleteSettingsWindowClose(window, contentHost, surface, generation);
		surface.Root.BeginAnimation(UIElement.OpacityProperty, opacity);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX);
		surface.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY);
		surface.Offset.BeginAnimation(TranslateTransform.YProperty, offset);
	}

	private static void CompleteSettingsWindowClose(Window window, ContentControl contentHost,
		SettingsWindowSurface? surface, int generation)
	{
		if (surface != null &&
			(!ReferenceEquals(_settingsWindowSurface, surface) ||
			surface.Generation != generation ||
			!surface.Closing))
			return;
		if (_settingsWindow != window || contentHost.Content == null)
			return;

		if (surface != null)
		{
			// Hold the final base value while clearing the clocks, so hiding cannot flash the card.
			surface.Root.Opacity = 0.0;
			ClearSettingsSurfaceAnimations(surface);
			surface.Generation++;
			surface.Closing = false;
		}
		using var watchdog = StallWatchdog.WatchOperation("Closing settings");
		CancelSettingsSearch();
		SettingsFocusRestorer.RestoreFocus(new WindowInteropHelper(window).Handle);
		window.Hide();
		ResetSettingsWindowTransition();
		try
		{
			RunDeferredActions();
		}
		finally
		{
			contentHost.Content = null;
			ReleaseSettingsPage();
			ScheduleSettingsClose();
		}
	}

	private static void CloseSettingsWindowWithoutAnimation(Window window)
	{
		_skipSettingsCloseAnimation = true;
		try
		{
			window.Close();
		}
		finally
		{
			_skipSettingsCloseAnimation = false;
		}
	}
}
