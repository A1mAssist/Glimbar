using System;
using System.Collections.Generic;
using System.Windows;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	internal static bool ShouldOfferWelcome(bool seen, bool openSettings, string? demoMode) =>
		!seen && !openSettings && demoMode is null;

	private void InitializeFirstRunSettings()
	{
		if (ShouldOfferWelcome(_settings.HasSeenWelcome, OpenSettingsOnStartup, DemoMode))
		{
			_settings = _settings with { HasSeenWelcome = true };
			QueueSettingsSave();
			RunAfterDelay(1500, ShowOnboardingSettings);
		}
	}

	private void ShowOnboardingSettings()
	{
		_cardOpenedDuringOnboarding = false;
		IslandWindowHost.ShowWelcomeTour(_settings, CreateSettingsContext(), QueueSettingsEdit, () => _cardOpenedDuringOnboarding,
			completed =>
			{
				AppLogger.Log(completed ? "Welcome: completed." : "Welcome: closed.");
				if (completed)
					PostToMainThread(StartOnboardingTour);
			});
	}

	private void StartOnboardingTour()
	{
		IslandWindowHost.CloseSettingsForTour();
		IslandWindow island = IslandWindow;
		IslandMetrics metrics = _islandMetrics;

		Rect GetCompactBounds()
		{
			NativeRect compactBounds = island.GetCompactScreenBounds();
			return new Rect(compactBounds.Left, compactBounds.Top, compactBounds.Right - compactBounds.Left, compactBounds.Bottom - compactBounds.Top);
		}

		Rect GetExpandedBounds()
		{
			NativeRect compactBounds = island.GetCompactScreenBounds();
			float pixelScale = (float)(compactBounds.Right - compactBounds.Left) / Math.Max(1f, metrics.CompactWidth);
			float openScale = _settings.OpenScale;
			float expandedWidth = metrics.ExpandedWidth * pixelScale * openScale;
			float expandedHeight = (island.TopGap + metrics.MaxExpandedHeight * openScale) * pixelScale;
			return new Rect((double)(compactBounds.Left + compactBounds.Right) / 2.0 - (double)(expandedWidth / 2f), compactBounds.Top, expandedWidth, expandedHeight);
		}

		List<TourStep> steps = new List<TourStep>
		{
			new TourStep(GetCompactBounds, GlimbarLocalization.Translate("This is Glimbar"), GlimbarLocalization.Translate("Rest your pointer on the island for a moment and it opens. Move away and it closes. It never takes your clicks."), () =>
			{
				PostToMainThread(() =>
				{
					foreach (IslandWindow window in _islandWindows)
					{
						window.SetHeldOpen(false);
						window.CloseUntilPointerLeaves();
					}
				});
			}),
			new TourStep(GetExpandedBounds, GlimbarLocalization.Translate("Everything in one card"), GlimbarLocalization.Translate("The tabs along the top: music, files, clipboard, widgets, calls, controls and your apps. Scroll over the card or click a tab to switch."), () =>
			{
				PostToMainThread(() =>
				{
					island.PanelController.SelectPanel(CardPanel.Media);
					island.SetHeldOpen(true);
				});
			}),
			new TourStep(GetExpandedBounds, GlimbarLocalization.Translate("A shelf for files"), GlimbarLocalization.Translate("Drag any file onto the island. It holds it while you find the right folder, and Phone sends it to your phone over your Wi-Fi."), () =>
			{
				PostToMainThread(() =>
				{
					island.PanelController.SelectPanel(CardPanel.Shelf);
					island.SetHeldOpen(true);
				});
			}),
			new TourStep(GetExpandedBounds, GlimbarLocalization.Translate("Copy once, keep it"), GlimbarLocalization.Translate("Turn on clipboard history to reuse copied text. Pin a line to keep it."), () =>
			{
				PostToMainThread(() =>
				{
					island.PanelController.SelectPanel(CardPanel.Clipboard);
					island.SetHeldOpen(true);
				});
			}),
			new TourStep(GetCompactBounds, GlimbarLocalization.Translate("In games, it gets out of the way"), GlimbarLocalization.Translate("To see FPS, CPU and GPU in games, turn on the game strip in Settings > Extensions > Performance monitoring."), () =>
			{
				PostToMainThread(() =>
				{
					foreach (IslandWindow window in _islandWindows)
					{
						window.SetHeldOpen(false);
						window.CloseUntilPointerLeaves();
					}
				});
			}),
			new TourStep(() =>
			{
				nint taskbarHandle = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null);
				nint trayHandle = ((taskbarHandle == 0) ? 0 : Win32NativeApi.FindWindowEx(taskbarHandle, 0, "TrayNotifyWnd", null));
				if (trayHandle != 0 && Win32NativeApi.GetWindowRect(trayHandle, out NativeRect trayBounds))
				{
					return new Rect(trayBounds.Left, trayBounds.Top, trayBounds.Right - trayBounds.Left, trayBounds.Bottom - trayBounds.Top);
				}
				int screenWidth = Win32NativeApi.GetSystemMetrics(0);
				int screenHeight = Win32NativeApi.GetSystemMetrics(1);
				return new Rect(screenWidth - 260, screenHeight - 48, 250.0, 44.0);
			}, GlimbarLocalization.Translate("Settings live here"), GlimbarLocalization.Translate("Right-click the Glimbar icon next to the clock for settings, and to take this tour again."))
		};
		_hudVisibleUntil = 0.0;
		IslandWindowHost.ShowTourOverlay(_settings, steps, () =>
		{
			PostToMainThread(() =>
			{
				foreach (IslandWindow window in _islandWindows)
				{
					window.SetHeldOpen(false);
					window.CloseUntilPointerLeaves();
				}
				AppLogger.Log("Tour: done.");
			});
		});
	}
}
