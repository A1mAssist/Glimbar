using System;
using System.Diagnostics;
using System.Windows.Threading;
using Glimbar.App.Features.AltTab;
using Glimbar.Core.Input;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

// Input registration, desktop COM objects and overview windows live on the same dispatcher.
internal sealed class TaskViewCoordinator(TaskbarInputCoordinator input,
	AltTabRingCoordinator ring, Action launchpad, Action<Action> postToMain, Stopwatch clock, Action<bool> reportTouchpadFailure) : IDisposable
{
	private volatile AppSettings? _settings;
	private volatile bool _disposed;
	private PrecisionTouchpadSource? _source;
	private WindowControlFactory? _controls;
	private volatile TaskViewSession? _view;
	private TouchpadAction? _tracking;
	private bool _closing, _deferred;
	private bool _reportedConflict;
	private volatile int _generation;
	internal bool IsShowing => _view != null;

	internal void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		_settings = settings;
		if (previous?.TaskViewEnabled != settings.TaskViewEnabled)
		{
			if (settings.TaskViewEnabled) _ = UiDispatcher.Dispatcher;
			input.SetTaskViewShortcut(settings.TaskViewEnabled ? RequestFromWindowsKey : null);
		}
		if (settings.TouchpadGestures == (previous?.TouchpadGestures ?? false)) return;
		ring.CancelSwipe();
		int generation = System.Threading.Interlocked.Increment(ref _generation);
		UiDispatcher.Post(() =>
		{
			if (_disposed || generation != _generation) return;
			StopTouchpad();
			if (!settings.TouchpadGestures) { reportTouchpadFailure(false); return; }
			_source = new PrecisionTouchpadSource(gesture =>
			{
				if (UiDispatcher.Dispatcher.CheckAccess()) Receive(gesture, generation);
				else UiDispatcher.Post(() => Receive(gesture, generation));
			});
			bool failed = !_source.Start();
			reportTouchpadFailure(failed);
			if (failed)
			{
				AppLogger.Log("Touchpad: raw input unavailable; shortcuts remain available.");
				StopTouchpad();
			}
		});
	}

	private bool RequestFromWindowsKey()
	{
		if (_disposed || _settings?.TaskViewEnabled != true || CaptureExclusionState.IsScreenshotActive()) return false;
		Toggle();
		return true;
	}

	internal void Toggle() => UiDispatcher.Post(() =>
	{
		if (_disposed || _settings is not { } settings || CaptureExclusionState.IsScreenshotActive()) return;
		if (_tracking == TouchpadAction.SwitchWindows) postToMain(ring.CancelSwipe);
		if (_tracking != null) _tracking = TouchpadAction.None;
		if (_view is { } current) current.Toggle();
		else if (TaskSwitcherDetector.IsTaskSwitcherOpen() || !Open(settings, preview: false)) NativeView();
	});

	private bool Open(AppSettings settings, bool preview)
	{
		try
		{
			// The settings dispatcher owns a separate mutable theme and icon cache.
			if (_controls == null)
			{
				var icons = new WindowIconService();
				_controls = new WindowControlFactory(new ThemeService(icons), icons);
			}
			_view = new TaskViewSession(_controls, settings, () => _view = null);
			if (_view.Present(preview)) return true;
		}
		catch (Exception ex) { AppLogger.Log("Task view: could not open the overview: " + ex.Message); }
		_view?.Dispose();
		return false;
	}

	private static void NativeView() => KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, 9);

	private void Receive(TouchpadGesture gesture, int generation)
	{
		if (_disposed || generation != _generation || _settings is not { TouchpadGestures: true } settings) return;
		bool first = _tracking == null;
		if (first)
		{
			if (gesture.Phase == TouchpadPhase.Cancel) return;
			_tracking = settings.GestureAction(gesture.Fingers, gesture.Direction);
			if (_tracking != TouchpadAction.None && !PrecisionTouchpadSource.WindowsActionOff(gesture.Fingers, gesture.Direction == TouchpadDirection.Tap))
			{
				_tracking = TouchpadAction.None;
				if (!_reportedConflict)
					AppLogger.Log("Touchpad: leaving gestures assigned in Windows to Windows. Set the corresponding swipe or tap to Nothing to use Glimbar.");
				_reportedConflict = true;
			}
			_closing = _view?.WantsOpen == true;
			_deferred = _tracking != TouchpadAction.None && TaskViewSession.ReduceMotion(settings);
			if (_closing && _tracking == TouchpadAction.ShowDesktop) _tracking = TouchpadAction.Overview;
		}
		var action = _tracking;
		if (gesture.Phase != TouchpadPhase.Update) _tracking = null;
		if (CaptureExclusionState.IsScreenshotActive())
		{
			gesture = gesture with { Phase = TouchpadPhase.Cancel };
			if (_tracking != null) _tracking = TouchpadAction.None;
		}
		if (action is null or TouchpadAction.None) return;
		if (_deferred && gesture.Phase != TouchpadPhase.Commit) return;
		if (action == TouchpadAction.Overview)
		{
			if (_view == null)
			{
				// A dismissed preview must not reopen on lift, even after a focus or display change.
				if (_closing || (!first && !_deferred) || gesture.Phase == TouchpadPhase.Cancel) return;
				bool preview = gesture.Phase == TouchpadPhase.Update;
				if (TaskSwitcherDetector.IsTaskSwitcherOpen() || !Open(settings, preview))
				{
					if (preview) _deferred = true;
					else NativeView();
					return;
				}
				if (!preview) return;
			}
			_view?.Follow(gesture, _closing);
			return;
		}
		if (action == TouchpadAction.SwitchWindows && !_closing)
		{
			postToMain(() =>
			{
				if (!_disposed && _generation == generation && !IsShowing) ring.Swipe(gesture, clock.Elapsed.TotalSeconds);
			});
			return;
		}
		if (gesture.Phase != TouchpadPhase.Commit) return;
		if (action == TouchpadAction.SwitchWindows)
		{
			_view?.Step(gesture.Direction == TouchpadDirection.Left ? 1 : -1);
			return;
		}
		_view?.Dispose();
		switch (action)
		{
			case TouchpadAction.ShowDesktop: postToMain(TaskbarDesktopMinimizer.ToggleDesktop); break;
			case TouchpadAction.SwitchDesktops:
				// Keep the native transition, including on builds without desktop management.
				KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, 17,
					gesture.Direction == TouchpadDirection.Left ? (ushort)39 : (ushort)37);
				break;
			case TouchpadAction.Launchpad: postToMain(launchpad); break;
			case TouchpadAction.Search: KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, KeyboardInputSender.SKey); break;
			case TouchpadAction.Notifications: ShellPanelLauncher.OpenNotificationCenter(); break;
		}
	}

	private void StopTouchpad()
	{
		_source?.Dispose();
		_source = null;
		if (_tracking != null) _view?.CancelDrag(_closing);
		_tracking = null;
		_reportedConflict = false;
	}

	public void Dispose()
	{
		_disposed = true;
		input.SetTaskViewShortcut(null);
		if (_settings?.TouchpadGestures != true && _view == null && _source == null) return;
		var dispatcher = UiDispatcher.Dispatcher;
		if (dispatcher.HasShutdownStarted) return;
		void Release() { StopTouchpad(); _view?.Dispose(); }
		if (dispatcher.CheckAccess()) Release();
		else
		{
			try { dispatcher.InvokeAsync(Release, DispatcherPriority.Send).Task.Wait(300); }
			catch (AggregateException ex) { AppLogger.Log("Task view: " + ex.GetBaseException().Message); }
		}
	}
}
