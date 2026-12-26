using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Capture;

internal sealed class CaptureCoordinator : IDisposable
{
	internal static readonly bool CaptureGlassSnapshot = Environment.GetEnvironmentVariable("GLIMBAR_GLASS_SNAPSHOT") == "1";

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _windows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly float _hudSeconds;
	private readonly Action _invalidateIsland;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly Action<Action> _postToMainThread;
	private readonly NotificationCoordinator _notifications;
	private readonly ShelfCoordinator _shelf;
	// Built after this coordinator; capture callbacks only run once the lifecycle starts.
	private RedrawRequest _redraw = null!;
	private DisplayCoordinator _display = null!;

	private readonly CaptureLibraryWatcher _captureLibraryWatcher = new();
	private readonly ScreenRecorder _screenRecorder;
	private readonly ConcurrentQueue<(string Path, string Kind, string Folder)> _pendingCaptureNotices = new();

	private int _captureWheelRemainder;
	private int _captureInProgress;
	private bool _captureExclusionEnabled;
	private IslandCaptureState _captureState = IslandCaptureState.CreateInitialState();
	private IslandCaptureInput _captureInput;
	private CaptureKind? _lastCaptureKind;
	private double _captureRequestedAt;
	private volatile bool _showCaptureWarning;
	private bool _captureWarningShown;
	private int _requestedCapturePhase;
	private int _acknowledgedCapturePhase;
	private int _currentCapturePhase;
	private volatile bool _screenshotHookEnabled;
	private ScreenshotKeyHook? _screenshotKeyHook;
	private bool _screenshotSessionActive;
	private string _screenshotSessionDescription = "";

	internal CaptureCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> windows,
		Stopwatch uptimeStopwatch,
		float hudSeconds,
		Action invalidateIsland,
		TaskbarOverlayCoordinator taskbarOverlays,
		PerformanceDiagnosticsCoordinator performance,
		Action<Action> postToMainThread,
		NotificationCoordinator notifications,
		ShelfCoordinator shelf)
	{
		_settingsStore = settingsStore;
		_windows = windows;
		_uptimeStopwatch = uptimeStopwatch;
		_hudSeconds = hudSeconds;
		_invalidateIsland = invalidateIsland;
		_taskbarOverlays = taskbarOverlays;
		_performance = performance;
		_postToMainThread = postToMainThread;
		_notifications = notifications;
		_shelf = shelf;
		_screenRecorder = new ScreenRecorder(() => _uptimeStopwatch.Elapsed.TotalSeconds);
	}

	internal void AttachCollaborators(RedrawRequest redraw, DisplayCoordinator display)
	{
		_redraw = redraw;
		_display = display;
	}

	internal bool IsRecording => _screenRecorder.IsRecording();

	internal double RecordingStartTimeSeconds => _screenRecorder.StartTimeSeconds;

	internal bool CaptureExclusionEnabled => _captureExclusionEnabled;

	internal bool ScreenshotSessionActive => _screenshotSessionActive;

	internal bool IsRecordingActivityVisible => IslandCapturePolicy.ShouldShowRecordingActivity(_screenRecorder.IsRecording(), IslandCapturePolicy.CanIncludeIslandInCapture(_captureInput.HideChosen, _captureInput.GlassReadsScreen));

	internal IReadOnlyList<CaptureItem> GetCaptures(CaptureKind kind) => _captureLibraryWatcher.GetCaptures(kind);

	internal SKImage? GetOrQueueThumbnail(string path) => _captureLibraryWatcher.GetOrQueueThumbnail(path);

	internal void ApplyRecorderSettings(AppSettings settings)
	{
		_screenRecorder.RecordMicrophone = settings.RecordMicrophone;
		_screenRecorder.RecordPcSound = settings.RecordPcSound;
	}

	internal void WireBackgroundServices()
	{
		_screenRecorder.RecordingStateChanged += _invalidateIsland;
		SubscribeCaptureLibraryEvents();
		_screenRecorder.AudioWarning += (string recordingError) =>
		{
			_notifications.Show(GlimbarLocalization.Translate("Recording"), recordingError, null, 0f, NoticeGlyph.Warning);
		};
		_screenRecorder.RecordingCompleted += (string recordingPath, string? error) =>
		{
			_captureLibraryWatcher.Refresh();
			if (error != null)
			{
				_notifications.Show(GlimbarLocalization.Translate("Recording failed"), error, null, 0f, NoticeGlyph.Warning);
			}
			else
			{
				_pendingCaptureNotices.Enqueue((recordingPath, GlimbarLocalization.Translate("Recording"), "Videos\\Glimbar"));
				_invalidateIsland();
			}
		};
	}

	internal void ReleaseUnusedThumbnails() => _captureLibraryWatcher.ReleaseUnusedThumbnails();

	internal void DrainSavedNotices()
	{
		while (_pendingCaptureNotices.TryDequeue(out var notice))
			ShowCaptureSavedNotice(notice.Path, notice.Kind, notice.Folder);
	}

	internal void SetLibraryEnabled(bool enabled) => _captureLibraryWatcher.SetEnabled(enabled);

	private void SubscribeCaptureLibraryEvents()
	{
		_captureLibraryWatcher.SetInProgressPathProvider(() => _screenRecorder.IsRecording() ? _screenRecorder.OutputPath : null);
		_captureLibraryWatcher.Changed += () =>
		{
			_redraw.Request();
			_invalidateIsland();
		};
		_captureLibraryWatcher.FilesChanged += () =>
		{
			_postToMainThread(() =>
			{
				foreach (IslandWindow item in _windows)
				{
					CaptureKind? captureKind = item.PanelController.ActiveCaptureKind;
					if (captureKind.HasValue)
					{
						CaptureKind valueOrDefault = captureKind.GetValueOrDefault();
						item.PanelController.ClampCaptureSelection(_captureLibraryWatcher.GetCaptures(valueOrDefault).Count, item.Renderer.MaxCaptureScroll);
					}
				}
			});
		};
	}

	internal bool TrySelectCaptureCard(IslandWindow window)
	{
		CaptureKind? captureKind = window.PanelController.ActiveCaptureKind;
		if (captureKind.HasValue)
		{
			CaptureKind valueOrDefault = captureKind.GetValueOrDefault();
			Hit hit = window.GetPointerHit();
			if (hit.Kind == IslandHit.CaptureCard)
			{
				int count = _captureLibraryWatcher.GetCaptures(valueOrDefault).Count;
				if (hit.Index >= count)
				{
					return false;
				}
				window.PanelController.SetCaptureTarget(hit.Index, count);
				window.PanelController.SelectCapture(hit.Index);
				_redraw.Request();
				_invalidateIsland();
				return true;
			}
		}
		return false;
	}

	internal bool OpenRecordingLauncher(IslandWindow window)
	{
		if (window.PanelController.OverlayActive || !window.PanelController.IsPanelAvailable(CardPanel.Launcher))
		{
			return false;
		}
		window.PanelController.SelectPanel(CardPanel.Launcher);
		window.PanelController.OpenCaptures(CaptureKind.Recording);
		if (!window.IsOpen)
		{
			window.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "a recording that ended (its Recordings screen)");
		}
		_redraw.Request();
		_invalidateIsland();
		return true;
	}

	internal void SwitchCaptureKind(IslandWindow window, CaptureKind kind)
	{
		if (kind == CaptureKind.Recording && _screenRecorder.IsRecording())
		{
			ToggleScreenRecording();
		}
		else
		{
			window.PanelController.OpenCaptures(kind);
		}
	}

	internal void HandleShortcut(IslandWindow window, IslandHit kind)
	{
		switch (kind)
		{
			case IslandHit.Screenshot:
				SwitchCaptureKind(window, CaptureKind.Screenshot);
				break;
			case IslandHit.Snip:
				SwitchCaptureKind(window, CaptureKind.Snip);
				break;
			case IslandHit.ScreenRecord:
				SwitchCaptureKind(window, CaptureKind.Recording);
				break;
			case IslandHit.StopRecording:
				if (_screenRecorder.IsRecording())
				{
					ToggleScreenRecording();
					OpenRecordingLauncher(window);
				}
				break;
		}
	}

	internal void HandlePanelClick(IslandWindow window, Hit hit)
	{
		CardPanelController cardPanelController = window.PanelController;
		CaptureKind? captureKind = cardPanelController.ActiveCaptureKind;
		if (!captureKind.HasValue)
		{
			return;
		}
		CaptureKind valueOrDefault = captureKind.GetValueOrDefault();
		IReadOnlyList<CaptureItem> readOnlyList = _captureLibraryWatcher.GetCaptures(valueOrDefault);
		switch (hit.Kind)
		{
			case IslandHit.CaptureBack:
				cardPanelController.CloseCaptures();
				_captureWheelRemainder = 0;
				break;
			case IslandHit.CaptureTab:
				cardPanelController.OpenCaptures((CaptureKind)hit.Index);
				break;
			case IslandHit.CaptureGridToggle:
				cardPanelController.ToggleCaptureGrid();
				break;
			case IslandHit.CaptureCard:
				if (hit.Index < readOnlyList.Count)
				{
					bool alreadySelected = cardPanelController.SelectedCaptureIndex == hit.Index;
					cardPanelController.SetCaptureTarget(hit.Index, readOnlyList.Count);
					if (alreadySelected)
					{
						cardPanelController.ToggleCaptureSelection(-1);
					}
					else
					{
						cardPanelController.SelectCapture(hit.Index);
					}
				}
				break;
			case IslandHit.CapturePrevious:
			case IslandHit.CaptureNext:
				{
					int direction = ((hit.Kind == IslandHit.CaptureNext) ? 1 : (-1));
					if (cardPanelController.CaptureGridView)
					{
						cardPanelController.SetCaptureScrollTarget(cardPanelController.CaptureScrollTarget + (float)direction * window.Renderer.CaptureRowStride, window.Renderer.MaxCaptureScroll);
					}
					else
					{
						cardPanelController.SetCaptureTarget(cardPanelController.CaptureTargetIndex + direction, readOnlyList.Count);
					}
					break;
				}
			case IslandHit.CaptureFolder when hit.Index < 0:
				RevealCaptureInExplorer(readOnlyList.Count > 0 ? readOnlyList[0].Path : null, valueOrDefault);
				break;
			case IslandHit.CaptureFolder:
			case IslandHit.CaptureCopy:
			case IslandHit.CaptureOpen:
				if (cardPanelController.SelectedCaptureIndex >= 0 && cardPanelController.SelectedCaptureIndex < readOnlyList.Count)
				{
					CaptureItem selectedCapture = readOnlyList[cardPanelController.SelectedCaptureIndex];
					cardPanelController.ToggleCaptureSelection(-1);
					if (hit.Kind == IslandHit.CaptureCopy)
					{
						CopyCaptureItem(selectedCapture);
					}
					else if (hit.Kind == IslandHit.CaptureFolder)
					{
						RevealCaptureInExplorer(selectedCapture.Path, valueOrDefault);
					}
					else
					{
						NotificationCoordinator.OpenPath(selectedCapture.Path);
					}
				}
				break;
			case IslandHit.CaptureTake:
				BeginCapture(window, valueOrDefault);
				break;
		}
		_redraw.Request();
	}

	internal void BeginCapture(IslandWindow window, CaptureKind kind)
	{
		switch (kind)
		{
			case CaptureKind.Screenshot:
				TakeScreenshot();
				return;
			case CaptureKind.Snip:
				ScheduleCapture(CaptureKind.Snip);
				return;
		}
		if (!_screenRecorder.IsRecording())
		{
			window.CloseUntilPointerLeaves();
		}
		ToggleScreenRecording();
	}

	internal void TakeScreenshot()
	{
		ScheduleCapture(CaptureKind.Screenshot);
	}

	internal void AccumulateWheel(IslandWindow window, CaptureKind kind, int delta)
	{
		_captureWheelRemainder += delta;
		if (Math.Abs(_captureWheelRemainder) >= 120)
		{
			int wheelSteps = _captureWheelRemainder / 120;
			_captureWheelRemainder -= wheelSteps * 120;
			CardPanelController cardPanelController = window.PanelController;
			if (cardPanelController.CaptureGridView)
			{
				cardPanelController.SetCaptureScrollTarget(cardPanelController.CaptureScrollTarget - (float)wheelSteps * window.Renderer.CaptureRowStride, window.Renderer.MaxCaptureScroll);
			}
			else
			{
				cardPanelController.SetCaptureTarget(cardPanelController.CaptureTargetIndex - wheelSteps, _captureLibraryWatcher.GetCaptures(kind).Count);
			}
		}
	}

	internal void StartCardDrag(CaptureKind? kind, int index)
	{
		if (kind is not { } captureKind)
			return;
		IReadOnlyList<CaptureItem> captures = _captureLibraryWatcher.GetCaptures(captureKind);
		if ((uint)index < (uint)captures.Count)
			ShelfService.StartDrag([captures[index].Path]);
	}

	internal void SyncCapturePolicy(bool captureGlass, bool snapshotSettled, bool cardShowing, bool atRest, double nowSeconds)
	{
		bool includeInScreenshot = SyncScreenshotKeyHook(captureGlass);
		var input = new IslandCaptureInput(
			HideChosen: _settingsStore.Current.HideFromCaptures,
			GlassReadsScreen: captureGlass && !snapshotSettled && !WindowCaptureService.IsWindowCaptureEnabled(),
			OwnShotActive: Volatile.Read(in _captureInProgress) > 0,
			OwnRecording: _screenRecorder.IsRecording(),
			CardShowing: cardShowing,
			AtRest: atRest,
			Now: nowSeconds);
		_captureState = IslandCapturePolicy.UpdateCaptureState(_captureState, in input);
		_captureInput = input;
		bool excludeFromCapture = IslandCapturePolicy.ShouldExcludeFromCapture(_captureState, in input) && !includeInScreenshot;
		if (excludeFromCapture != _captureExclusionEnabled)
		{
			_captureExclusionEnabled = excludeFromCapture;
			foreach (IslandWindow window in _windows)
				window.SetExcludedFromCapture(excludeFromCapture);
		}
		PublishScreenshotHookState();
		if (_lastCaptureKind is { } captureKind && IslandCapturePolicy.CanProceedWithCapture(_captureState, in input, _captureRequestedAt))
		{
			_lastCaptureKind = null;
			RunCaptureJob(captureKind, input);
		}
	}

	internal void RefreshScreenshotSession(bool force = false)
	{
		bool active = ScreenshotSessionDetector.TryGetActive(force, out string description);
		if (active == _screenshotSessionActive)
		{
			return;
		}
		_screenshotSessionActive = active;
		if (active)
		{
			_screenshotSessionDescription = description;
			AppLogger.Log($"Screenshot session: {description}; holding the island closed");
		}
		else
		{
			AppLogger.Log($"Screenshot session: ended ({_screenshotSessionDescription}); waiting for the pointer to leave");
			_screenshotSessionDescription = "";
		}
		foreach (IslandWindow window in _windows)
		{
			window.SetScreenshotSessionActive(active);
		}
	}

	private void ScheduleCapture(CaptureKind kind)
	{
		if (Interlocked.CompareExchange(ref _captureInProgress, 1, 0) != 0)
		{
			return;
		}
		foreach (IslandWindow item in _windows)
		{
			item.CloseUntilPointerLeaves();
		}
		_lastCaptureKind = kind;
		_captureRequestedAt = _uptimeStopwatch.Elapsed.TotalSeconds;
		_performance.UpdatePerformanceBudget();
		_invalidateIsland();
		Task.Delay(TimeSpan.FromSeconds(1.55)).ContinueWith(delegate
		{
			_invalidateIsland();
		}, TaskScheduler.Default);
	}

	private void RunCaptureJob(CaptureKind kind, IslandCaptureInput input)
	{
		bool includeGlass = input.GlassReadsScreen && !input.HideChosen && Volatile.Read(in _requestedCapturePhase) == 0;
		_showCaptureWarning = !includeGlass && IslandCapturePolicy.ShouldShowGlassCaptureWarning(input.HideChosen, input.GlassReadsScreen, _captureWarningShown);
		_captureWarningShown |= _showCaptureWarning;
		_ = Task.Run(() => RunCaptureAsync(kind, includeGlass));
	}

	private async Task RunCaptureAsync(CaptureKind kind, bool includeGlass)
	{
		int started = 0;
		void CaptureOnce()
		{
			if (Interlocked.Exchange(ref started, 1) != 0) return;
			try
			{
				if (kind == CaptureKind.Snip)
				{
					ScreenshotLauncher.LaunchSnippingTool();
					SnipSaver.WatchForSnipAndSave(path =>
					{
						_pendingCaptureNotices.Enqueue((path, "Snip", @"Pictures\Screenshots"));
						_invalidateIsland();
					});
				}
				else
				{
					string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
					string path = ScreenshotLauncher.SaveVirtualScreenCapture(folder);
					_pendingCaptureNotices.Enqueue((path, GlimbarLocalization.Translate("Screenshot"), @"Pictures\Screenshots"));
				}
			}
			catch (Exception ex)
			{
				AppLogger.Log("Screenshot failed: " + ex.Message);
				_notifications.Show(GlimbarLocalization.Translate("Screenshot failed"), ex.Message, null, 0f, NoticeGlyph.Warning);
			}
		}

		try
		{
			await Task.Delay(150);
			if (includeGlass)
				await CaptureScreenshotAsync(kind == CaptureKind.Snip ? ScreenshotKey.SnipChord : ScreenshotKey.PrintScreen, CaptureOnce);
			else
				CaptureOnce();
		}
		finally
		{
			Interlocked.Exchange(ref _captureInProgress, 0);
			_invalidateIsland();
		}
	}

	internal static string GetCaptureGlassWarning()
	{
		return GlimbarLocalization.Translate("Glass looks can't appear in captures; pick a solid look such as Black.");
	}

	internal void ToggleScreenRecording()
	{
		if (_screenRecorder.IsRecording())
		{
			_screenRecorder.StopRecording();
			return;
		}
		string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Glimbar");
		if (!_screenRecorder.TryStartRecording(text, out string recordingError))
		{
			_notifications.Show(GlimbarLocalization.Translate("Recording"), recordingError, null, 0f, NoticeGlyph.Warning);
		}
		_performance.UpdatePerformanceBudget();
		if (_screenRecorder.IsRecording() && IslandCapturePolicy.ShouldShowGlassCaptureWarning(_captureInput.HideChosen, _captureInput.GlassReadsScreen, _captureWarningShown))
		{
			_captureWarningShown = true;
			_notifications.Show(GlimbarLocalization.Translate("Recording"), GetCaptureGlassWarning(), null, 0f, NoticeGlyph.Warning);
		}
	}

	private bool SyncScreenshotKeyHook(bool enabled)
	{
		bool includeInScreenshot = (_currentCapturePhase = Volatile.Read(in _requestedCapturePhase)) == 2 && !_settingsStore.Current.HideFromCaptures;
		if (CaptureExclusionState.SetScreenshotActive(includeInScreenshot))
		{
			_taskbarOverlays.ResetTaskbarOverlays();
			UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
		}
		_screenshotHookEnabled = enabled && !WindowCaptureService.IsWindowCaptureEnabled() && !_settingsStore.Current.HideFromCaptures && !_display.HasVisibleFullscreenIsland() && !CaptureGlassSnapshot;
		if (_screenshotHookEnabled && _screenshotKeyHook == null)
		{
			_screenshotKeyHook = new ScreenshotKeyHook(() => _screenshotHookEnabled && Volatile.Read(in _requestedCapturePhase) == 0, TriggerScreenshotCapture);
		}
		return includeInScreenshot;
	}

	private void PublishScreenshotHookState()
	{
		Volatile.Write(ref _acknowledgedCapturePhase, _currentCapturePhase);
	}

	private void TriggerScreenshotCapture(ScreenshotKey key, Action action)
	{
		_ = CaptureScreenshotAsync(key, action);
	}

	private async Task CaptureScreenshotAsync(ScreenshotKey key, Action action)
	{
		bool captured = false;
		try
		{
			try
			{
				ScreenCaptureService.SetPausedForScreenshot(true);
				await SetCapturePhaseAndWait(1).ConfigureAwait(continueOnCapturedContext: false);
				if (!(await ScreenCaptureService.WaitForCapturesToFinishAsync(TimeSpan.FromMilliseconds(250L)).ConfigureAwait(continueOnCapturedContext: false)))
				{
					AppLogger.Log("Screenshots: a glass read was still going; this shot leaves the glass out");
					return;
				}
				await SetCapturePhaseAndWait(2).ConfigureAwait(continueOnCapturedContext: false);
				await Task.Delay(150).ConfigureAwait(continueOnCapturedContext: false);
				action();
				captured = true;
				AppLogger.Log($"Screenshots: {key} went on with the glass let in");
				long tickCount = Environment.TickCount64;
				await Task.Delay(1500).ConfigureAwait(continueOnCapturedContext: false);
				while (Environment.TickCount64 - tickCount < 60000 && ScreenshotKeyHook.IsSnippingOverlayVisible())
				{
					await Task.Delay(200).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screenshots: " + exception.Message);
			}
		}
		finally
		{
			if (!captured)
			{
				action();
			}
			await SetCapturePhaseAndWait(3).ConfigureAwait(continueOnCapturedContext: false);
			await Task.Delay(150).ConfigureAwait(continueOnCapturedContext: false);
			ScreenCaptureService.SetPausedForScreenshot(false);
			Volatile.Write(ref _requestedCapturePhase, 0);
			_invalidateIsland();
		}
	}

	private async Task SetCapturePhaseAndWait(int phase)
	{
		Volatile.Write(ref _requestedCapturePhase, phase);
		_invalidateIsland();
		long deadlineTicks = Environment.TickCount64 + 300;
		while (Volatile.Read(in _acknowledgedCapturePhase) != phase && Environment.TickCount64 < deadlineTicks)
		{
			await Task.Delay(4).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private void ShowCaptureSavedNotice(string path, string label, string folder)
	{
		if (_settingsStore.Current.CapturesToShelf)
		{
			_shelf.AddIncomingFile(path);
		}
		if (folder == "Videos\\Glimbar" && OpenRecordingLauncher(_windows[0]))
		{
			return;
		}
		bool showGlassWarning = folder != "Videos\\Glimbar" && _showCaptureWarning;
		if (showGlassWarning)
		{
			_showCaptureWarning = false;
		}
		Task.Run(async () =>
		{
			string text = await MediaFileClassifier.DescribeMediaFile(path);
			string savedMessage = showGlassWarning ? GetCaptureGlassWarning() : text.Length > 0
				? GlimbarLocalization.TranslateFormat("{0}, in {1}. Click to open.", text, folder)
				: GlimbarLocalization.TranslateFormat("In {0}. Click to open.", folder);
			_notifications.Show(GlimbarLocalization.TranslateFormat("{0} saved", GlimbarLocalization.Translate(label)), savedMessage, () =>
			{
				NotificationCoordinator.OpenPath(path);
			}, _hudSeconds + 4f, NoticeGlyph.Camera);
		});
	}

	private void CopyCaptureItem(CaptureItem item)
	{
		UiDispatcher.Post(() =>
		{
			try
			{
				DataObject dataObject = new DataObject();
				dataObject.SetFileDropList(new StringCollection { item.Path });
				if (!item.IsVideo)
				{
					BitmapImage bitmapImage = new BitmapImage();
					bitmapImage.BeginInit();
					bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
					bitmapImage.UriSource = new Uri(item.Path);
					bitmapImage.EndInit();
					bitmapImage.Freeze();
					dataObject.SetImage(bitmapImage);
				}
				System.Windows.Clipboard.SetDataObject(dataObject, copy: true);
				_postToMainThread(() =>
				{
					_notifications.Show(GlimbarLocalization.Translate("Copied"), Path.GetFileName(item.Path), null, 0f, NoticeGlyph.Camera);
				});
			}
			catch (Exception exception) when (exception is COMException or IOException or NotSupportedException or UriFormatException)
			{
				AppLogger.Log("Copy capture: " + exception.Message);
				_postToMainThread(() =>
				{
					_notifications.Show(GlimbarLocalization.Translate("Could not copy"), exception.Message, null, 0f, NoticeGlyph.Warning);
				});
			}
		});
	}

	private static void RevealCaptureInExplorer(string? path, CaptureKind kind)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback((path != null && File.Exists(path)) ? new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
			{
				UseShellExecute = true
			} : new ProcessStartInfo((kind == CaptureKind.Recording) ? CaptureLibraryWatcher.GetRecordingsFolder() : CaptureLibraryWatcher.GetScreenshotsFolder())
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
		{
			AppLogger.Log("Show in folder: " + exception.Message);
		}
	}

	public void Dispose()
	{
		_screenshotKeyHook?.Dispose();
		_screenshotKeyHook = null;
		_screenRecorder.Dispose();
		_captureLibraryWatcher.Dispose();
	}
}
