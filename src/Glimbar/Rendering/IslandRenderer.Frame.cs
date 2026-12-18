using System;
using Glimbar.App;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Rules;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public void DrawFrame(SKCanvas canvas, float deviceScale, float stageWidth, CardPanelController controller, MediaSnapshot media, SKImage? artwork, HudContent hud, PanelContent content, DateTimeOffset now, double nowSeconds)
	{
		float presence = controller.Presence;
		if (presence <= 0.001f)
		{
			_hitRegions.Clear();
			return;
		}
		bool previousLightSurface = _lightSurface;
		ApplyThemePalette(Theme);
		AdvanceFrameClock(nowSeconds);
		ResetHitAnimationsOnPanelChange(controller.CurrentPanel);
		_cornerRoundness = Math.Clamp(controller.CornerRoundness, 0f, 1f);
		_hitRegions.Clear();
		SetMediaSnapshot(media, artwork);
		int saveCount = canvas.Save();
		if (presence < 0.999f)
		{
			byte alpha = (byte)Math.Clamp((int)MathF.Round(presence * 255f), 0, 255);
			_presenceLayerPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, alpha);
			canvas.SaveLayer(_presenceLayerPaint);
		}
		try
		{
			DrawIslandFrame(canvas, deviceScale, stageWidth, controller, media, artwork, hud, content, now, nowSeconds);
		}
		finally
		{
			canvas.RestoreToCount(saveCount);
			_fillPaint.Shader = null;
			_hairlineStrokePaint.PathEffect = null;
			_lightSurface = previousLightSurface;
			IconPainter.PixelSnap = 0f;
		}
	}

	private void DrawIslandFrame(SKCanvas canvas, float deviceScale, float stageWidth, CardPanelController controller, MediaSnapshot media, SKImage? artwork, HudContent hud, PanelContent content, DateTimeOffset now, double nowSeconds)
	{
		canvas.Scale(deviceScale);
		SKRect islandBounds = GetUnscaledIslandBounds(controller, stageWidth);
		float presence = controller.Presence;
		if (presence < 0.999f)
		{
			// Recede toward the docked edge while fading, then settle back out from it.
			SKPoint presenceOrigin = GetZoomOrigin(islandBounds, stageWidth);
			float presenceScale = 0.94f + 0.06f * presence;
			canvas.Scale(presenceScale, presenceScale, presenceOrigin.X, presenceOrigin.Y);
			float retreat = (1f - presence) * 4f;
			canvas.Translate(Side switch
			{
				IslandSide.Left => -retreat,
				IslandSide.Right => retreat,
				_ => 0f
			}, Side == IslandSide.Top ? -retreat : 0f);
		}
		_zoomScale = GetCardScale(controller);
		_zoomOrigin = GetZoomOrigin(islandBounds, stageWidth);
		if (_zoomScale != 1f)
		{
			canvas.Scale(_zoomScale, _zoomScale, _zoomOrigin.X, _zoomOrigin.Y);
		}
		IconPainter.PixelSnap = (OpenScale == 1f) ? 0f : EdgeFadeMask.Evaluate(GetPanelExpansion(controller));
		if (controller.Mode == IslandMode.Hidden && IsPathTooThin(islandBounds))
		{
			return;
		}
		float cornerRadius = controller.CornerRadius;
		float notchFlare = GetNotchFlare(controller);
		SKRect pathBounds = islandBounds;
		SKPath? islandPath = notchFlare > 0.01f
			? GetOrCreateIslandPath(ref _islandPath, ref _islandPathKey, pathBounds, cornerRadius, notchFlare, Side)
			: null;
		RegisterHit(IslandHit.Body, islandBounds);
		IslandSurface islandSurface = ResolveIslandSurface(controller);
		_clearSurface = islandSurface == IslandSurface.Clear;
		bool useBlackBackdrop = islandSurface == IslandSurface.Black;
		if (islandSurface != IslandSurface.Theme)
		{
			_lightSurface = false;
		}
		bool useGlass = Theme.Glass && islandSurface == IslandSurface.Theme;
		ChromaFinish? chromaFinish = islandSurface == IslandSurface.Theme ? Theme.Chroma : null;
		bool isExpanded = controller.Mode == IslandMode.Expanded;
		bool drawPanel = (isExpanded || controller.IsFadingOutPanel) && controller.ExpandedOpacity > 0.001f;
		SKRect panelBounds = drawPanel ? GetPanelRect(islandBounds, controller) : default;
		bool showMedia = controller.CurrentPanel == CardPanel.Media || (controller.Mode != IslandMode.Expanded && !controller.IsCollapsingNonMediaPanel);
		bool mediaBranch = controller.Mode != IslandMode.Overlay &&
			!(controller.Mode != IslandMode.Expanded && controller.OverlayActive && controller.HudProgress < 0.999f) &&
			media.HasSession && controller.HudProgress < 0.999f;
		bool showIdleFace = controller.IsIdleFaceVisible && content.Idle.Face != IdleFaceKind.Empty;
		if (mediaBranch)
		{
			UpdateMediaAppearance(controller, media, artwork);
		}
		bool coveredByAlbum = mediaBranch && IsAlbumBackdropOpaque(controller, showMedia, showIdleFace);
		_chromaCpuTintApplied = false;
		if (!coveredByAlbum && !_clearSurface && (!useGlass || !TryDrawLiquidGlassSurface(canvas, islandPath, pathBounds, cornerRadius, notchFlare)) &&
			(chromaFinish is null || !TryDrawChromaSurface(canvas, islandPath, pathBounds, cornerRadius, notchFlare, chromaFinish, controller, showMedia, showIdleFace, mediaBranch)))
		{
			_fillPaint.Color = (useBlackBackdrop ? _darkBackdrop : Theme.Pill);
			if (islandPath is null)
				DrawRoundRect(canvas, pathBounds, cornerRadius, _fillPaint);
			else
				canvas.DrawPath(islandPath, _fillPaint);
			if (useGlass)
			{
				if (islandPath is null)
					DrawRoundRect(canvas, pathBounds, cornerRadius, GetGlassHighlightPaint(pathBounds, false));
				else
					DrawGlassHighlight(canvas, islandPath, pathBounds);
			}
		}
		bool roundedCompositeDrawn = false;
		bool roundedAlbumDrawn = false;
		bool plainClipSkipped = false;
		bool chromaClipSkipped = false;
		bool stableTopMedia = islandPath is null && !IsSideDocked() && mediaBranch && showMedia &&
			!controller.IsFadingOutPanel && controller.Presence >= 0.999f &&
			controller.HudProgress <= 0.001f && !showIdleFace && !IsTrackFlipActive();
		bool stableExpandedMedia = drawPanel && controller.Mode == IslandMode.Expanded &&
			controller.CurrentPanel == CardPanel.Media && controller.ExpandedOpacity >= 0.999f &&
			controller.CompactOpacity <= 0.001f && controller.Expansion >= 0.999f &&
			_playingAmount >= 0.999f && GetPausedArtworkDimming(controller) <= 0.003f;
		bool stableCompactMedia = !drawPanel && controller.Mode == IslandMode.Compact &&
			controller.CurrentPanel == CardPanel.Media && controller.Expansion <= 0.001f &&
			controller.CompactOpacity >= 0.999f;
		if (stableTopMedia)
		{
			if (coveredByAlbum && stableExpandedMedia)
			{
				roundedCompositeDrawn = TryDrawRoundedMediaComposite(canvas, islandBounds, controller, cornerRadius);
			}
			else if (coveredByAlbum && stableCompactMedia)
			{
				roundedAlbumDrawn = TryDrawRoundedAlbumSnapshot(canvas, islandBounds, controller, cornerRadius);
			}
			else if (!coveredByAlbum && (stableExpandedMedia || stableCompactMedia) &&
				!useGlass && chromaFinish is null && !_clearSurface && _albumBackgroundAmount <= 0.001f &&
				Theme.Name is "black" or "pureblack" or "purewhite" or "graphite")
			{
				plainClipSkipped = true;
			}
			else if (canvas.Context == null && chromaFinish is not null && stableExpandedMedia &&
				(_chromaCpuTintApplied || !_backdropPaletteInitialized || _musicCardArtwork is null))
			{
				chromaClipSkipped = true;
			}
		}
		bool skipOuterClip = roundedCompositeDrawn || roundedAlbumDrawn || plainClipSkipped || chromaClipSkipped;
		canvas.Save();
		if (!skipOuterClip)
		{
			if (islandPath is null)
				ClipRoundRect(canvas, pathBounds, cornerRadius);
			else
				canvas.ClipPath(islandPath, SKClipOperation.Intersect, antialias: true);
		}
		int hitsBeforePanel = _hitRegions.Count;
		if (controller.Mode == IslandMode.Expanded || controller.IsFadingOutPanel)
		{
			DrawThemeAmbience(canvas, islandBounds, controller.Expansion, cornerRadius, coveredByAlbum);
		}
		UpdateHudSparkleStart(controller, hud);
		if (controller.Mode == IslandMode.Overlay || (controller.Mode != IslandMode.Expanded && controller.OverlayActive && controller.HudProgress < 0.999f))
		{
			DrawPerformanceOverlay(canvas, islandBounds, controller, content, now, stageWidth - _metrics.StagePadding * 2f);
		}
		else if (mediaBranch)
		{
			float artworkOpacity = FadeWeight.Compute(showIdleFace, controller.CurrentPanel == CardPanel.Media, showMedia, controller.Expansion, controller.CompactOpacity, controller.HudProgress);
			if (roundedCompositeDrawn)
			{
				_mediaCompositeApplied = true;
			}
			else if (roundedAlbumDrawn || plainClipSkipped)
			{
				_mediaCompositeApplied = false;
			}
			else
			{
				DrawAlbumBackdrop(canvas, islandBounds, controller, showMedia, showIdleFace);
			}
			if (artworkOpacity > 0.001f)
			{
				DrawArtwork(canvas, islandBounds, controller, artwork, artworkOpacity);
			}
			if (controller.CompactOpacity > 0.001f)
			{
				if (showIdleFace)
				{
					DrawIdleFace(canvas, islandBounds, controller.CompactOpacity, content, now);
				}
				else
				{
					DrawCompactMedia(canvas, islandBounds, controller, media, content, nowSeconds);
				}
			}
			if (drawPanel && showMedia)
			{
				DrawExpandedMedia(canvas, panelBounds, GetAlbumArtworkBounds(islandBounds, controller), controller.ExpandedOpacity, media, now);
			}
		}
		else if (!media.HasSession && controller.CompactOpacity > 0.001f && controller.Mode == IslandMode.Idle && controller.CurrentLiveActivity == LiveActivity.None && !content.Timer.IsActive() && content.Idle.Face != IdleFaceKind.Empty)
		{
			DrawIdleFace(canvas, islandBounds, controller.CompactOpacity, content, now);
		}
		else if (!media.HasSession && controller.CompactOpacity > 0.001f && controller.Mode is IslandMode.Idle or IslandMode.Compact)
		{
			if (IsSideDocked())
			{
				DrawSideLiveActivity(canvas, islandBounds, controller.CompactOpacity, controller.CurrentLiveActivity, content, nowSeconds);
			}
			else
			{
				switch (controller.CurrentLiveActivity)
				{
					case LiveActivity.Call:
						DrawCallStatusRow(canvas, islandBounds, controller.CompactOpacity, content);
						break;
					case LiveActivity.Download:
						DrawDownloadStatusRow(canvas, islandBounds, controller.CompactOpacity, content, nowSeconds);
						break;
					case LiveActivity.Export:
						DrawExportStatusRow(canvas, islandBounds, controller.CompactOpacity, content);
						break;
					case LiveActivity.Recording:
						DrawRecordingStatusRow(canvas, islandBounds, controller.CompactOpacity, content, nowSeconds);
						break;
					case LiveActivity.Agent:
						DrawAgentPill(canvas, islandBounds, controller.CompactOpacity, content, nowSeconds);
						break;
					default:
						if (content.Timer.IsActive())
						{
							DrawTimerPill(canvas, islandBounds, controller.CompactOpacity, content);
						}
						break;
				}
			}
		}
		if (controller.Mode == IslandMode.Idle && controller.CurrentLiveActivity == LiveActivity.None && controller.CompactOpacity > 0.001f)
		{
			DrawPrivacyDot(canvas, IsSideDocked() ? SKRect.Create(islandBounds.Left, islandBounds.Bottom - islandBounds.Width, islandBounds.Width + 12f - islandBounds.Width / 2f, islandBounds.Width) : islandBounds, controller.CompactOpacity, content.Privacy);
		}
		if (drawPanel)
		{
			int panelSaveCount = canvas.Save();
			try
			{
				switch (controller.CurrentPanel)
				{
					case CardPanel.Shelf:
						DrawShelfPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Clipboard:
						DrawClipboardPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Notifications:
						DrawNoticePanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Widgets:
						DrawWidgetsPanel(canvas, panelBounds, controller.ExpandedOpacity, content, now);
						break;
					case CardPanel.Call:
						DrawCallPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Tiles:
						DrawTilesPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Controls:
						DrawControlsPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Launcher:
						{
							CaptureKind? captureKind = controller.ActiveCaptureKind;
							if (captureKind.HasValue)
							{
								CaptureKind capture = captureKind.GetValueOrDefault();
								DrawCapturePanel(canvas, panelBounds, controller.ExpandedOpacity, content, controller, capture);
							}
							else
							{
								DrawLauncherPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
							}
							break;
						}
					case CardPanel.Agents:
						DrawAgentsPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Proxy:
						DrawProxyPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Phone:
						break;
				}
			}
			catch (Exception exception)
			{
				LogDrawFailure(controller.CurrentPanel.ToString(), exception);
			}
			finally
			{
				canvas.RestoreToCount(panelSaveCount);
			}
			DrawPanelTabs(canvas, panelBounds, controller, controller.ExpandedOpacity, content.Launcher.Recording);
			DrawPrivacyRow(canvas, panelBounds, controller.ExpandedOpacity, content);
			if (!isExpanded)
			{
				_hitRegions.RemoveRange(hitsBeforePanel, _hitRegions.Count - hitsBeforePanel);
			}
		}
		if (controller.HudProgress > 0.001f)
		{
			int hudSaveCount = canvas.Save();
			try
			{
				DrawHud(canvas, islandBounds, controller.HudProgress, hud);
			}
			catch (Exception ex2)
			{
				LogDrawFailure("the " + hud.Kind.ToString() + " pop-up", ex2);
			}
			finally
			{
				canvas.RestoreToCount(hudSaveCount);
			}
		}
		canvas.Restore();
		if (_clearSurface)
		{
			DrawHudSparkles(canvas, islandBounds);
			return;
		}
		float edgeStrength = (useGlass ? (GetGlassEdgeStrength(islandBounds) * ((IsSideDocked() && IslandBackdrop is not null) ? 0.4f : 1f)) : 1f);
		_edgePaint.Color = Theme.Edge is { } edge && (useGlass || !Theme.Glass)
			? edge.WithAlpha((byte)((useGlass ? 102 : 76) * edgeStrength))
			: SKColors.White.WithAlpha((byte)((useGlass ? 46 : 20) * edgeStrength));
		SKRect innerBounds = SKRect.Inflate(pathBounds, -0.5f, -0.5f);
		float innerRadius = MathF.Max(0f, cornerRadius - 0.5f);
		SKPath? path = notchFlare > 0.01f
			? GetOrCreateIslandPath(ref _innerEdgePath, ref _innerEdgePathKey, innerBounds, innerRadius, notchFlare, Side)
			: null;
		if (notchFlare > 0f)
		{
			float clipFlare = MathF.Min(notchFlare, ((IsSideDocked() ? islandBounds.Width : islandBounds.Height) - 1f) / 2f);
			canvas.Save();
			canvas.ClipRect(Side switch
			{
				IslandSide.Left => new SKRect(islandBounds.Left, islandBounds.Top + 0.5f - clipFlare + 1f, islandBounds.Right + 2f, islandBounds.Bottom - 0.5f + clipFlare - 1f),
				IslandSide.Right => new SKRect(islandBounds.Left - 2f, islandBounds.Top + 0.5f - clipFlare + 1f, islandBounds.Right, islandBounds.Bottom - 0.5f + clipFlare - 1f),
				_ => new SKRect(islandBounds.Left + 0.5f - clipFlare + 1f, islandBounds.Top, islandBounds.Right - 0.5f + clipFlare - 1f, islandBounds.Bottom + 2f),
			});
			if (path is null)
				DrawRoundRect(canvas, innerBounds, innerRadius, _edgePaint);
			else
				canvas.DrawPath(path, _edgePaint);
			canvas.Restore();
		}
		else
		{
			if (path is null)
				DrawRoundRect(canvas, innerBounds, innerRadius, _edgePaint);
			else
				canvas.DrawPath(path, _edgePaint);
		}
		if (LightGarlandPainter.IsChristmasTheme(Theme) && islandSurface == IslandSurface.Theme && !IsSideDocked())
		{
			DrawGarlandFinish(canvas, islandBounds, cornerRadius, notchFlare);
		}
		DrawHudSparkles(canvas, islandBounds);
	}

	private void LogDrawFailure(string component, Exception exception)
	{
		_fillPaint.Shader = null;
		_hairlineStrokePaint.PathEffect = null;
		if (_reportedRenderErrors.Add((component, exception.GetType())))
		{
			AppLogger.Log($"Island: drawing {component} failed: {exception}");
		}
	}
}
