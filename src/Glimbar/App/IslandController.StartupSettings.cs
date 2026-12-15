using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Microsoft.Win32;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private static AppSettings LoadStartupSettings()
	{
		AppSettings settings = WallpaperSafetyGuard.ApplySafetyRecovery(SurfaceSafetyGuard.ApplyRolloutRecovery(AppSettings.Load()));
		string? affectedAdapter = D3D12CompositionRenderer.FindAffectedAdapterName();
		D3D12CompositionRenderer.AffectedAdapterName = affectedAdapter;
		D3D12CompositionRenderer.SetSoftwareRenderingForced(Glimbar.Core.UiSupport.GraphicsAdapterPolicy.ShouldUseSoftware(settings.ProcessorDrawing, settings.CardDrawing, affectedAdapter != null));
		if (settings.ProcessorDrawing)
		{
			AppLogger.Log("Graphics: drawing with the processor (Settings > Advanced)");
		}
		else if (D3D12CompositionRenderer.IsSoftwareRenderingForced())
		{
			AppLogger.Log("Graphics: drawing with the processor by default: " + affectedAdapter + " drives a screen (RTX 50 drivers can show a black box round the island; Settings > Advanced turns this off)");
		}
		else if (affectedAdapter != null)
		{
			AppLogger.Log("Graphics: " + affectedAdapter + " drives a screen; the graphics card draws (processor drawing turned off in Settings > Advanced)");
		}
		if (Enum.TryParse<IslandPosition>(Environment.GetEnvironmentVariable("GLIMBAR_DEMO_POSITION"), true, out var position))
			settings = settings with { Position = position, EdgeMargin = 220 };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_SURFACE") is { Length: > 0 } surface)
			settings = settings with { Surface = surface, Accent = ThemePalette.GetMatchingAccentKey(surface) ?? settings.Accent };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_STRIP_EVERYWHERE") == "1")
			settings = settings with { GamerOverlay = true, GameStripEverywhere = true };
		if (Environment.GetEnvironmentVariable("GLIMBAR_DEMO_BAR") is { Length: > 0 } bar)
			settings = settings with { ProgressBar = bar };
		GlimbarLocalization.SetLanguage(settings.Language);
		FontCatalog.SelectFont(settings.Font);
		return settings;
	}

	private void PostToMainThread(Action action)
	{
		_pendingUiActions.Enqueue(action);
		InvalidateIsland();
	}

	private void RunTestHang()
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_HANG") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the loop stops for 20 s in 15 s (GLIMBAR_TEST_HANG=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(delegate
		{
			PostToMainThread(() =>
			{
				AppLogger.Log("Test: the loop stops now");
				Thread.Sleep(TimeSpan.FromSeconds(20L));
				AppLogger.Log("Test: the loop runs again");
			});
		}, TaskScheduler.Default);
	}

	private void RunTestSlowSound()
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_SLOW_SOUND") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the sound thread is held for 9 s in 15 s (GLIMBAR_TEST_SLOW_SOUND=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(task =>
		{
			SoundDispatcher.Instance.Enqueue("the test hold", () =>
			{
				Thread.Sleep(TimeSpan.FromSeconds(9L));
			});
			for (int delaySeconds = 1; delaySeconds <= 9; delaySeconds++)
			{
				int second = delaySeconds;
				_ = Task.Delay(TimeSpan.FromSeconds(second)).ContinueWith(delegate
				{
					PostToMainThread(() =>
					{
						long timestamp = Stopwatch.GetTimestamp();
						_audioOutputService.PollPeakLevel();
						_audioSessionMonitor.GetLatestPeakLevel();
						if (second == 1)
						{
							_audioOutputService.QueueVolumeChange(_audioOutputService.VolumeSnapshot.Level);
						}
						AppLogger.Log($"Test: the loop ran {second} s into the hold; its sound asks took {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0.0} ms");
					});
				}, TaskScheduler.Default);
			}
		}, TaskScheduler.Default);
	}

	private void ApplyAccessibilitySettings(IslandWindow window)
	{
		window.Renderer.HighContrast = SettingValueCoercion.CoerceBool(_settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		bool reduceMotion = SettingValueCoercion.CoerceBool(_settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		window.PanelController.ReduceMotion = reduceMotion;
		window.Renderer.ReduceMotion = reduceMotion;
		LiquidMorphController.AnimationsEnabled = !reduceMotion;
		window.NeedsRedraw = true;
	}

	private void HandleUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
	{
		bool refreshLocale = e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Locale;
		PostToMainThread(() =>
		{
			if (refreshLocale)
			{
				CultureInfo.CurrentCulture.ClearCachedData();
				if (GlimbarLocalization.RefreshSystemLanguage(_settings.Language))
				{
					RefreshLanguageFonts(_settings);
					InvalidateDesktopWidgetRenderCache();
					IslandWindowHost.RefreshSettingsWindow();
				}
				foreach (IslandWindow item in _islandWindows)
				{
					item.PanelController.SetOverlayWidth(ComputeOverlayStripWidth(_settings, item));
				}
			}
			foreach (IslandWindow window in _islandWindows)
			{
				ApplyAccessibilitySettings(window);
			}
			DisplayPixelGeometry.InvalidateCache();
			_redraw.Request();
		});
	}
}
