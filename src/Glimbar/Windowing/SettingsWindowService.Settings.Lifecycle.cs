using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public void ShowSettingsWindow(AppSettings settings, SettingsContext context,
		Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		long queuedAt = Environment.TickCount64;
		GetUiDispatcher().BeginInvoke(() =>
		{
			long delay = Environment.TickCount64 - queuedAt;
			if (delay > 400)
				AppLogger.Log($"Settings: waited {delay} ms for the window thread before opening");

			_settingsContextSnapshot = (settings, context, updateSettings);
			if (!PendingSettingsTarget.HasValue)
			{
				if (_settingsWindow is { IsVisible: true } current)
				{
					if (ResumeClosingSettingsWindow(current))
					{
						ActivateWindow(current);
						return;
					}
					ActivateWindow(current);
					return;
				}
			}
			BuildAndShowSettingsWindow(settings, context, updateSettings);
		});
	}

	private (double Scale, bool RightToLeft, Color Surface, bool Glass) GetSettingsAppearance() =>
		(_uiScale, GlimbarLocalization.CurrentLanguage.RightToLeft, GetSurfaceColor(), _glassEnabled);

	private void BuildAndShowSettingsWindow(AppSettings settings, SettingsContext context,
		Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		var elapsed = Stopwatch.StartNew();
		using var watchdog = StallWatchdog.WatchOperation("Settings");
		// Building the page applies its theme and text scale before the shell can be compared.
		FrameworkElement content = BuildGeneralSettingsPage(settings, context, updateSettings);
		var appearance = GetSettingsAppearance();
		Window window;
		ContentControl contentHost;
		bool reused;
		if (_settingsWindow is { } current && _settingsContentHost is { } host && appearance == _settingsAppearanceKey)
		{
			(window, contentHost) = (current, host);
			reused = true;
		}
		else
		{
			(window, contentHost) = CreateSettingsWindowShell(appearance);
			reused = false;
		}
		if (reused)
			CancelClosingSettingsWindow(window);
		if (!window.IsVisible)
			ConstrainSettingsWindow(window);
		window.FontFamily = _bodyFontFamily;
		window.Title = GlimbarLocalization.Translate("Glimbar settings");
		window.FlowDirection = appearance.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		contentHost.Content = content;

		var state = new SettingsWindowState(this, window, elapsed, reused);
		if (!window.IsVisible && !_isRestoringScroll)
		{
			window.LayoutUpdated += state.LogFirstLayout;
			LogSettingsPageMetrics("its pages are built");
		}

		if (_previousSettingsWindow is { } previous)
		{
			_previousSettingsWindow = null;
			ShowReplacementSettingsWindow(window, previous, state);
			return;
		}
		// A locale change can refresh the open page while another application has focus.
		if (reused && _isRestoringScroll && window.IsVisible)
			return;

		bool firstShow = !window.IsVisible;
		SettingsWindowSurface? openSurface = firstShow
			? PrepareSettingsWindowOpen(window, animate: !_isRestoringScroll)
			: null;
		ActivateWindow(window);
		if (firstShow)
		{
			if (openSurface != null)
				StartSettingsWindowOpen(window, openSurface);
			else
				QueueReleaseNotes(window);
			TrackFirstDraw();
		}
	}

	private void ShowReplacementSettingsWindow(Window window, Window previous, SettingsWindowState state)
	{
		previous.Topmost = true;
		previous.IsHitTestVisible = false;
		DisposeIslandSurfaces(previous);
		// Keep the old frame visible until the replacement has drawn or the one-second timeout expires.
		state.WaitForReplacement(previous);
		window.ShowActivated = previous.WindowState == WindowState.Maximized || window.WindowState == WindowState.Maximized;
		try
		{
			window.Show();
		}
		catch (InvalidOperationException exception)
		{
			AppLogger.Log($"Settings swap: the rebuilt window could not show as it was ({exception.Message}); shown as a plain window");
			window.WindowState = WindowState.Normal;
			window.ShowActivated = true;
			window.Show();
		}
	}

	private (Window Window, ContentControl Host) CreateSettingsWindowShell((double Scale, bool RightToLeft, Color Surface, bool Glass) key)
	{
		Window? existingWindow = _settingsWindow;
		Window window = new Window
		{
			Width = 800.0,
			Height = 740.0,
			MinWidth = 576.0,
			MinHeight = 496.0,
			WindowStartupLocation = WindowStartupLocation.CenterScreen,
			ShowInTaskbar = true,
			FontFamily = _bodyFontFamily,
			Icon = GetApplicationIcon()
		};
		ContentControl contentHost = new ContentControl
		{
			Focusable = false,
			IsTabStop = false
		};
		ConfigureDialogWindow(window, contentHost, 16.0, true, false, false, transparentSurface: true);
		ConstrainSettingsWindow(window);
		window.SourceInitialized += (_, _) =>
		{
			ApplyProcessWindowIcons(window);
			InstallSettingsWindowHook(window);
		};
		window.StateChanged += (_, _) => HandleSettingsWindowStateChanged(window);
		AttachSoftwareRenderingFallback(window);
		window.KeyDown += (_, keyEvent) =>
		{
			if (keyEvent.Key == Key.Escape && Keyboard.FocusedElement is not TextBox)
				window.Close();
		};
		window.Closing += (_, closing) =>
		{
			if (_isRecreatingSettingsWindow || _settingsWindow != window || window.Dispatcher.HasShutdownStarted)
				return;

			HandleSettingsWindowClosing(window, contentHost, closing);
		};
		if (existingWindow != null)
		{
			window.Left = existingWindow.Left;
			window.Top = existingWindow.Top;
			window.WindowStartupLocation = WindowStartupLocation.Manual;
			if (_isRestoringScroll)
			{
				window.Width = existingWindow.Width;
				window.Height = existingWindow.Height;
				if (existingWindow.WindowState == WindowState.Maximized)
				{
					window.WindowState = WindowState.Maximized;
				}
				_previousSettingsWindow = existingWindow;
			}
			else
			{
				CloseSettingsWindowShell(existingWindow);
			}
		}
		_settingsWindow = window;
		_settingsContentHost = contentHost;
		_settingsAppearanceKey = key;
		return (window, contentHost);
	}

	private void CloseSettingsWindowShell(Window window)
	{
		AbandonSettingsWindowTransition(window);
		_isRecreatingSettingsWindow = true;
		try
		{
			window.Close();
		}
		finally
		{
			_isRecreatingSettingsWindow = false;
		}
	}

	public void PreloadSettingsWindow(AppSettings settings, SettingsContext context,
		Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		if (SkipSettingsPreload)
			return;

		GetUiDispatcher().BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
		{
			if (_settingsWindow != null || PendingSettingsTarget.HasValue || SkipSettingsPreload)
				return;
			try
			{
				var elapsed = Stopwatch.StartNew();
				var page = BuildGeneralSettingsPage(settings, context, updateSettings);
				var shell = CreateSettingsWindowShell(GetSettingsAppearance());
				new WindowInteropHelper(shell.Window).EnsureHandle();
				page.Measure(new Size(800, 740));
				AppLogger.Log($"Settings: ready in the background in {elapsed.ElapsedMilliseconds} ms");
				ScheduleSettingsClose(_settingsPreloadCloseDelay);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings warm-up: " + exception);
				if (_settingsWindow is { IsVisible: false }) ScheduleSettingsClose(_settingsPreloadCloseDelay);
			}
			finally { ReleaseSettingsPage(); }
		});
	}

	internal void RefreshSettingsWindow()
	{
		if (_settingsWindow is not { } window || _settingsScrollViewer is not { } viewer)
			return;

		window.Dispatcher.BeginInvoke(() =>
		{
			if (_settingsWindow != window || _settingsScrollViewer != viewer || !window.IsVisible ||
				IsSettingsWindowClosing(window) || !_settingsContextSnapshot.HasValue)
				return;

			var (settings, context, update) = _settingsContextSnapshot.Value;
			_pendingScrollRestore = _settingsPageId is { } page ? (page, viewer.VerticalOffset) : null;
			_isRestoringScroll = true;
			try
			{
				BuildAndShowSettingsWindow(_pushedSettings ?? settings, context, update);
			}
			finally
			{
				_isRestoringScroll = false;
				_pendingScrollRestore = null;
			}
		});
	}

	private void ScheduleSettingsClose(TimeSpan? delay = null)
	{
		_settingsCloseTimer?.Stop();
		var timer = _settingsCloseTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = delay ?? _settingsCloseDelay };
		timer.Tick += (_, _) =>
		{
			timer.Stop();
			if (_settingsCloseTimer != timer) return;
			_settingsCloseTimer = null;
			if (_settingsWindow is not { IsVisible: false } window)
				return;

			CloseSettingsWindowShell(window);
			ReleaseSettingsContent();
			AppLogger.Log(delay.HasValue
				? "Settings: the window built ahead is let go; the code stays loaded"
				: "Settings: released after being closed for a minute");
			WindowReleased?.Invoke();
		};
		timer.Start();
	}

	// The shell has a grace period. Its detached pages, editors and callbacks do not.
	private void ReleaseSettingsPage()
	{
		CancelSettingsSearch();
		foreach (var timer in _settingsFeedbackTimers) timer.Stop();
		_settingsFeedbackTimers.Clear();
		_sectionAnimations.Clear();
		_settingsScrollViewer = null;
		_settingsPageId = null;
		_lyricStyleRow = null;
		_powerPlanRow = null;
		_lockDesktopWidgetsRow = null;
		_liveWallpaperToggle = null;
		_currentPageRebuildAction = null;
		_widgetPreviewRefreshAction = null;
		_pendingLayoutActions.Clear();
		_deferredVersionActions.Clear();
		_settingsSearchEntries.Clear();
		_screenshotHideToggles.Clear();
		_glassCaptureToggles.Clear();
		_hotkeyStatusLabels.Clear();
	}

	internal void CloseSettingsForTour()
	{
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
		if (dispatcher == null)
			return;
		dispatcher.BeginInvoke((Action)(() =>
		{
			if (_settingsWindow is { IsVisible: true } window)
				CloseSettingsWindowWithoutAnimation(window);
		}));
	}

	private void ReleaseSettingsContent()
	{
		ReleaseSettingsPage();
		// The warm sidebar belongs to this shell. Drop its tree, cached pages and results together.
		_navigationRows = null;
		ResetSettingsPageState();
		_settingsCloseTimer?.Stop();
		_settingsCloseTimer = null;
		_settingsWindow = null;
		_settingsContentHost = null;
		_settingsAppearanceKey = default;
		_settingsContextSnapshot = null;
		_pendingScrollRestore = null;
		ResetSettingsWindowTransition();
		_windowIconService.ClearGlyphCache();
		_runningAppService.ClearCache();
		_installedAppService.Clear();
	}
}
