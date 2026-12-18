using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Glimbar.Windowing;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void StartCaptureLibraryWatchers()
	{
		_captureLibraryWatcher.SetInProgressPathProvider(() => _screenRecorder.IsRecording() ? _screenRecorder.OutputPath : null);
		_captureLibraryWatcher.Changed += () =>
		{
			_redraw.Request();
			InvalidateIsland();
		};
		_shelfThumbnailCache.ThumbnailReady += () =>
		{
			_redraw.Request();
			InvalidateIsland();
		};
		_captureLibraryWatcher.FilesChanged += () =>
		{
			PostToMainThread(() =>
			{
				foreach (IslandWindow item in _islandWindows)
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
		_captureLibraryWatcher.StartWatching();
	}

	private bool TrySelectCaptureCard(IslandWindow window)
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
				InvalidateIsland();
				return true;
			}
		}
		return false;
	}

	private bool OpenRecordingLauncher(IslandWindow window)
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
		InvalidateIsland();
		return true;
	}

	private void SwitchCaptureKind(IslandWindow window, CaptureKind kind)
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

	private void HandleCapturePanelHit(IslandWindow window, Hit hit)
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
						OpenPath(selectedCapture.Path);
					}
				}
				break;
			case IslandHit.CaptureTake:
				BeginCapture(window, valueOrDefault);
				break;
		}
		_redraw.Request();
	}

	private void BeginCapture(IslandWindow window, CaptureKind kind)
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

	private void AccumulateCaptureWheel(IslandWindow window, CaptureKind kind, int delta)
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
				Clipboard.SetDataObject(dataObject, copy: true);
				PostToMainThread(() =>
				{
					_notifications.Show(GlimbarLocalization.Translate("Copied"), Path.GetFileName(item.Path), null, 0f, NoticeGlyph.Camera);
				});
			}
			catch (Exception exception) when (exception is COMException or IOException or NotSupportedException or UriFormatException)
			{
				AppLogger.Log("Copy capture: " + exception.Message);
				PostToMainThread(() =>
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
}
