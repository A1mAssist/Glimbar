using System;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Core.Rules;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private ProcessRuleSet ProcessRuleSet
	{
		get
		{
			var rules = _settings.AppRules;
			if (rules != _appRules)
			{
				_appRules = rules;
				_processRuleSet = new ProcessRuleSet(rules.Select(rule => ((string?)rule.Process, (RuleBehaviour)rule.Behaviour)));
			}
			return _processRuleSet;
		}
	}

	private static RuleBehaviour? ResolveProcessRule(ProcessRuleSet rules, ForegroundWindowWatcher watcher)
	{
		return rules.LookupForScreen(new ScreenApps(watcher.ForegroundProcessName, !watcher.IsForegroundDesktopOrOnAnotherMonitor(), watcher.ForegroundIsGame, watcher.OccludingProcessName));
	}

	private static bool ShouldHideForRule(RuleBehaviour? rule, ForegroundWindowWatcher watcher)
	{
		if (rule != RuleBehaviour.Game)
		{
			if (!rule.HasValue)
			{
				return watcher.ForegroundIsGame;
			}
			return false;
		}
		return true;
	}

	private void UpdateIslandPlacement(IslandWindow window, bool leftDown)
	{
		Occlusion occlusion = window.CurrentOcclusion;
		RuleBehaviour? ruleBehaviour = ResolveProcessRule(ProcessRuleSet, window.ForegroundWatcher);
		bool isFullscreen = occlusion == Occlusion.Fullscreen;
		window.IsFullscreenOrGame = isFullscreen || ShouldHideForRule(ruleBehaviour, window.ForegroundWatcher);
		bool hasOverlayItems = OverlayStripMetrics.HasAnyItem(_settings.OverlayItems);
		Placement placement = global::Glimbar.Core.Security.PlacementResolver.Resolve(new PlacementFacts(occlusion switch
		{
			Occlusion.Fullscreen => Cover.Fullscreen,
			Occlusion.Covered => Cover.Covered,
			_ => Cover.None,
		}, ruleBehaviour, window.ForegroundWatcher.ForegroundIsGame, window.ForegroundWatcher.ExclusiveFullscreen, _settings.GamerOverlay, hasOverlayItems, _settings.GameStripEverywhere, _settings.HideInFullscreen, _uptimeStopwatch.Elapsed.TotalSeconds < Math.Min(_reminderDismissAt, _reminderRevealUntil), _hiddenByUser, _settings.GameStripFullscreen, window.ForegroundWatcher.ForegroundIsFullscreen));
		bool overlayActive = placement.Overlay;
		if (DemoMode == "strip")
		{
			overlayActive = hasOverlayItems;
		}
		window.PanelController.SetOverlayActive(overlayActive);
		window.UpdateOverlayPlacement(overlayActive, _settings, _uptimeStopwatch.Elapsed.TotalSeconds, isFullscreen);
		window.SetBackdropSuspended(!global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.IsGlassActive(global::Glimbar.Core.Media.Lyrics.IslandSurfaceMapper.ParseBackground(_settings.GameStripBackground), overlayActive, window.IsFullscreenOrGame));
		if (window.Renderer.UseSlimSurface != window.IsFullscreenOrGame)
		{
			window.Renderer.UseSlimSurface = window.IsFullscreenOrGame;
			window.NeedsRedraw = true;
		}
		window.PanelController.SetForceSlim(placement.ForceSlim);
		window.PanelController.SetCovered(placement.Covered);
		bool windowDragged = WindowDragWatch.Shared.IsWindowBeingDragged(leftDown, Environment.TickCount64);
		bool snapFlyoutOverhead = window.UpdateSnapFlyoutOverhead(windowDragged, _uptimeStopwatch.Elapsed.TotalSeconds);
		window.SetHidden(placement.Hide);
		window.SetSnapSuppressed(snapFlyoutOverhead);
		if (placement.Hide)
			_fullscreenHintActive = false;
		else
			HandleFullscreenTaskbarHint(window, isFullscreen);
	}

	private void HandleFullscreenTaskbarHint(IslandWindow window, bool fullscreen)
	{
		if (_exclusiveHintShown || _settings.HasSeenExclusiveHint || !_settings.GamerOverlay)
		{
			return;
		}
		if (fullscreen && window.ForegroundWatcher.ExclusiveFullscreen)
		{
			_fullscreenHintActive = true;
		}
		else if (!fullscreen && _fullscreenHintActive)
		{
			_fullscreenHintActive = false;
			_exclusiveHintShown = true;
			AppSettings settings = _settings with { };
			settings.HasSeenExclusiveHint = true;
			_settings = settings;
			QueueSettingsSave();
			RunAfterDelay(800, () =>
			{
				ShowNotification(GlimbarLocalization.Translate("Game strip not showing?"), GlimbarLocalization.Translate("Set the game to borderless or windowed fullscreen."), null, _islandMetrics.HudSeconds + 6f, NoticeGlyph.Warning);
			});
		}
	}
}
