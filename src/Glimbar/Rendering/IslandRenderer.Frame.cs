using System;
using Glimbar.App;
using Glimbar.Core.Activities;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Rules;
using Glimbar.Core.Widgets;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public void DrawFrame(SKCanvas canvas, float deviceScale, float stageWidth, CardPanelController controller, MediaSnapshot media, SKImage? artwork, HudContent hud, PanelContent content, DateTimeOffset now, double nowSeconds)
	{
		_glassSurfaces.BeginNativeFrame();
		AdvanceFrameClock(nowSeconds);
		float presence = controller.Presence;
		_painters.Companion.ResetHit();
		if (presence <= 0.001f)
		{
			SyncCompanionWhileHidden(controller);
			_hitRegions.Clear();
			_islandPaths.ClearIslandShape();
			return;
		}
		bool previousLightSurface = _lightSurface;
		ApplyThemePalette(Theme);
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

	private void DrawIslandFrame(SKCanvas canvas, float deviceScale, float stageWidth, CardPanelController controller, MediaSnapshot media, SKImage? artwork, HudContent hud, in PanelContent content, DateTimeOffset now, double nowSeconds)
	{
		_painters.Companion.AdvanceAnimation(CreateCompanionFrameState(controller));
		_painters.Hud.UpdateAnimation(hud.Suppressed ? 0f : controller.HudProgress, hud.Kind);
		_painters.Media.RenderScale = deviceScale * MathF.Max(1f, OpenScale); canvas.Scale(deviceScale);
		SKRect islandBounds = GetUnscaledIslandBounds(controller, stageWidth);
		float presence = controller.Presence;
		if (presence < 0.999f)
		{
			// Recede toward the docked edge while fading, then settle back out from it.
			SKPoint presenceOrigin = GetZoomOrigin(islandBounds, stageWidth);
			float presenceScale = 0.94f + 0.06f * presence;
			canvas.Scale(presenceScale, presenceScale, presenceOrigin.X, presenceOrigin.Y);
			float retreat = (1f - presence) * 4f;
			canvas.Translate(Side == IslandSide.Left ? -retreat : Side == IslandSide.Right ? retreat : 0f,
				Side == IslandSide.Top ? -retreat : Side == IslandSide.Bottom ? retreat : 0f);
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
			_islandPaths.ClearIslandShape();
			return;
		}
		float cornerRadius = controller.CornerRadius;
		float notchFlare = GetNotchFlare(controller);
		SKRect pathBounds = islandBounds;
		SKPath? islandPath = _islandPaths.UpdateIslandShape(pathBounds, cornerRadius, notchFlare, Side);
		RegisterHit(IslandHit.Body, islandBounds);
		IslandSurface islandSurface = ResolveIslandSurface(controller);
		// Reveal the theme from the solid camera silhouette on the existing opening spring.
		float housing = controller.CompactOverride != null && !controller.OverlayActive ? controller.CompactOpacity : 0f;
		if (housing >= 1f) islandSurface = IslandSurface.Black;
		_clearSurface = islandSurface == IslandSurface.Clear;
		bool useBlackBackdrop = islandSurface == IslandSurface.Black;
		if (islandSurface != IslandSurface.Theme || housing > 0.5f)
		{
			_lightSurface = false;
		}
		bool useGlass = Theme.Glass && islandSurface == IslandSurface.Theme;
		ChromaFinish? chromaFinish = islandSurface == IslandSurface.Theme ? Theme.Chroma : null;
		bool isExpanded = controller.Mode == IslandMode.Expanded;
		bool drawPanel = (isExpanded || controller.IsFadingOutPanel) && controller.ExpandedOpacity > 0.001f;
		SKRect panelBounds = drawPanel ? GetPanelRect(islandBounds, controller) : default;
		IslandActivity shownPrimary = _painters.Companion.PrimaryShown;
		IslandActivity previousPrimary = _painters.Companion.PreviousPrimary;
		float slotMorph = _painters.Companion.GetSlotMorphProgress();
		bool primaryMedia = controller.PrimaryActivity == IslandActivity.Media && media.HasSession;
		bool expandedMedia = drawPanel && controller.CurrentPanel == CardPanel.Media && media.HasSession;
		bool companionMedia = controller.CompanionActivity == IslandActivity.Media
			|| _painters.Companion.CompanionShown == IslandActivity.Media
			|| (slotMorph < 0.999f && previousPrimary == IslandActivity.Media);
		bool primaryTransition = previousPrimary != shownPrimary && slotMorph < 0.999f;
		float mediaPrimaryWeight = shownPrimary == IslandActivity.Media
			? (primaryTransition ? CompanionPainter.SlotInWeight(slotMorph) : 1f)
			: (primaryTransition && previousPrimary == IslandActivity.Media ? CompanionPainter.SlotOutWeight(slotMorph) : 0f);
		bool compactMediaVisible = controller.Mode != IslandMode.Expanded
			&& mediaPrimaryWeight > 0.001f
			&& controller.CompactOpacity > 0.001f;
		bool showMedia = expandedMedia || compactMediaVisible;
		bool mediaBranch = media.HasSession && controller.HudProgress < 0.999f
			&& controller.Mode != IslandMode.Overlay
			&& !(controller.Mode != IslandMode.Expanded && controller.OverlayActive && controller.HudProgress < 0.999f)
			&& (expandedMedia || compactMediaVisible);
		bool showIdleFace = primaryMedia && controller.IsIdleFaceVisible && content.Idle.Face != IdleFaceKind.Empty;
		MediaPaintState mediaState = CreateMediaPaintState(controller);
		if (media.HasSession && (mediaBranch || primaryMedia || expandedMedia || companionMedia || shownPrimary == IslandActivity.Media))
		{
			_painters.Media.UpdateMediaAppearance(media, artwork, mediaState);
		}
		bool showAlbum = mediaBranch && (controller.CompactOverride == null || expandedMedia);
		bool coveredByAlbum = showAlbum && !primaryTransition && _painters.Media.IsAlbumBackdropOpaque(mediaState, showMedia, showIdleFace);
		SKColor? agentKeyline = _painters.Companion.UpdateAgentKeyline(content.Agents, controller.CompanionSeparation > 0f);
		DrawCompanion(canvas, islandBounds, controller, islandSurface, artwork, content, nowSeconds);
		_chromaCpuTintApplied = false;
		if (!coveredByAlbum && !_clearSurface && (!useGlass || !TryDrawLiquidGlassSurface(canvas, islandPath, pathBounds, cornerRadius, notchFlare)) &&
			(chromaFinish is null || !TryDrawChromaSurface(canvas, islandPath, pathBounds, cornerRadius, notchFlare, chromaFinish, controller, showMedia, showIdleFace, showAlbum)))
		{
			_fillPaint.Color = housing >= 1f ? SKColors.Black : useBlackBackdrop ? _darkBackdrop : Theme.Pill;
			if (islandPath is null)
				DrawRoundRect(canvas, pathBounds, cornerRadius, _fillPaint);
			else
				canvas.DrawPath(islandPath, _fillPaint);
			if (useGlass)
			{
				if (islandPath is null)
					_glassHighlights.DrawRoundedRect(canvas, pathBounds, cornerRadius, Side);
				else
					_glassHighlights.DrawPath(canvas, islandPath, pathBounds, Side);
			}
		}
		bool roundedCompositeDrawn = false;
		bool roundedAlbumDrawn = false;
		bool plainClipSkipped = false;
		bool chromaClipSkipped = false;
		bool stableTopMedia = islandPath is null && !IsSideDocked() && mediaBranch && showMedia &&
			!controller.IsFadingOutPanel && controller.Presence >= 0.999f &&
			controller.HudProgress <= 0.001f && !showIdleFace && !_painters.Media.IsTrackFlipActive();
		bool stableExpandedMedia = drawPanel && controller.Mode == IslandMode.Expanded &&
			controller.CurrentPanel == CardPanel.Media && controller.ExpandedOpacity >= 0.999f &&
			controller.CompactOpacity <= 0.001f && controller.Expansion >= 0.999f && !controller.IsAnimating &&
			_painters.Media.PlayingAmount >= 0.999f && _painters.Media.GetPausedArtworkDimming(mediaState) <= 0.003f && !primaryTransition;
		bool stableCompactMedia = !drawPanel && controller.Mode == IslandMode.Compact &&
			controller.CurrentPanel == CardPanel.Media && controller.Expansion <= 0.001f &&
			controller.CompactOpacity >= 0.999f && !primaryTransition;
		if (stableTopMedia)
		{
			if (coveredByAlbum && stableExpandedMedia)
			{
				roundedCompositeDrawn = _painters.Media.TryDrawRoundedMediaComposite(canvas, islandBounds, mediaState, cornerRadius);
			}
			else if (coveredByAlbum && stableCompactMedia)
			{
				roundedAlbumDrawn = _painters.Media.TryDrawRoundedAlbumSnapshot(canvas, islandBounds, mediaState, cornerRadius);
			}
			else if (!coveredByAlbum && (stableExpandedMedia || stableCompactMedia) &&
				!useGlass && chromaFinish is null && !_clearSurface && (!showAlbum || _painters.Media.AlbumBackgroundAmount <= 0.001f) &&
				Theme.Name is "black" or "pureblack" or "purewhite" or "graphite")
			{
				plainClipSkipped = true;
			}
			else if (canvas.Context == null && chromaFinish is not null && stableExpandedMedia &&
				(_chromaCpuTintApplied || !_painters.Media.BackdropPaletteInitialized || _painters.Media.MusicCardArtwork is null))
			{
				chromaClipSkipped = true;
			}
		}
		bool skipOuterClip = roundedCompositeDrawn || roundedAlbumDrawn || plainClipSkipped || chromaClipSkipped;
		canvas.Save();
		if (!skipOuterClip)
		{
			if (islandPath is null) RoundedClipMask.BeginLayer(canvas, pathBounds);
			else
				canvas.ClipPath(islandPath, SKClipOperation.Intersect, antialias: true);
			if (housing is > 0f and < 1f)
			{
				_fillPaint.Color = SKColors.Black.WithAlpha((byte)(255f * housing));
				canvas.DrawRect(SKRect.Inflate(pathBounds, notchFlare, 0f), _fillPaint);
			}
		}
		int hitsBeforePanel = _hitRegions.Count;
		if (controller.Mode == IslandMode.Expanded || controller.IsFadingOutPanel)
		{
			DrawThemeAmbience(canvas, islandBounds, controller.Expansion, cornerRadius, coveredByAlbum);
		}
		if (controller.Mode == IslandMode.Overlay || (controller.Mode != IslandMode.Expanded && controller.OverlayActive && controller.HudProgress < 0.999f))
		{
			_painters.Overlay.Draw(canvas, islandBounds, controller.HudProgress, content, now, stageWidth - _metrics.StagePadding * 2f);
		}
		else
		{
			if (mediaBranch)
			{
				float artworkOpacity = FadeWeight.Compute(showIdleFace, expandedMedia, showMedia, controller.Expansion, controller.CompactOpacity, controller.HudProgress);
				if (roundedCompositeDrawn)
				{
					_painters.Media.MediaCompositeApplied = true;
				}
				else if (roundedAlbumDrawn || plainClipSkipped || !showAlbum)
				{
					_painters.Media.MediaCompositeApplied = false;
				}
				else if (expandedMedia)
				{
					_painters.Media.DrawAlbumBackdrop(canvas, panelBounds, mediaState, true, showIdleFace, _chromaCpuTintApplied, stableExpandedMedia);
				}
				else if (mediaPrimaryWeight > 0.001f && controller.CompactOpacity > 0.001f)
				{
					int backdropSave = canvas.Save();
					if (mediaPrimaryWeight < 0.999f)
					{
						_presenceLayerPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)Math.Clamp((int)MathF.Round(mediaPrimaryWeight * 255f), 0, 255));
						canvas.SaveLayer(_presenceLayerPaint);
					}
					_painters.Media.DrawAlbumBackdrop(canvas, islandBounds, mediaState, false, showIdleFace, _chromaCpuTintApplied, stableCompactMedia);
					canvas.RestoreToCount(backdropSave);
				}
				if (artworkOpacity > 0.001f)
				{
					float visibleArtwork = expandedMedia ? artworkOpacity : artworkOpacity * mediaPrimaryWeight;
					if (visibleArtwork > 0.001f)
						_painters.Media.DrawArtwork(canvas, islandBounds, mediaState, artwork, visibleArtwork);
				}
				if (expandedMedia)
				{
					_painters.Media.DrawExpandedMedia(canvas, panelBounds,
						MediaPainter.GetAlbumArtworkBounds(islandBounds, mediaState), controller.ExpandedOpacity, media, now);
				}
			}
			if (controller.CompactOpacity > 0.001f && controller.HudProgress < 0.999f)
			{
				if (primaryTransition)
				{
					bool previousIdleFace = previousPrimary == IslandActivity.Media
						&& _painters.Companion.PreviousCompanion == IslandActivity.None
						&& controller.HasMediaSession && controller.AnimateIdleFace;
					DrawPrimaryCompactLayer(canvas, islandBounds, mediaState, previousPrimary, CompanionPainter.SlotOutWeight(slotMorph), media, content, now, nowSeconds, registerHits: false, mediaIdleFace: previousIdleFace);
				}
				float newWeight = primaryTransition ? CompanionPainter.SlotInWeight(slotMorph) : 1f;
				if (!primaryTransition || shownPrimary != previousPrimary)
				{
					DrawPrimaryCompactLayer(canvas, islandBounds, mediaState, shownPrimary, newWeight, media, content, now, nowSeconds, registerHits: true, mediaIdleFace: controller.IsIdleFaceVisible);
				}
			}
		}
		if (controller.Mode == IslandMode.Idle && controller.CompactOpacity > 0.001f
			&& (controller.PrimaryActivity == IslandActivity.None || controller.IsIdleFaceVisible))
		{
			_painters.LiveActivities.DrawPrivacyDot(canvas, IsSideDocked() ? SKRect.Create(islandBounds.Left, islandBounds.Bottom - islandBounds.Width, islandBounds.Width + 12f - islandBounds.Width / 2f, islandBounds.Width) : islandBounds, controller.CompactOpacity, content.Privacy);
		}
		if (drawPanel)
		{
			int panelSaveCount = canvas.Save();
			try
			{
				switch (controller.CurrentPanel)
				{
					case CardPanel.Activities:
						_painters.LiveActivities.DrawManager(canvas, panelBounds, controller, content, media, nowSeconds);
						break;
					case CardPanel.Shelf:
						_painters.Shelf.DrawPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Clipboard:
						_painters.Clipboard.DrawClipboardPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Notifications:
						DrawNoticePanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Widgets:
						_painters.Widget.DrawWidgetsPanel(canvas, panelBounds, controller.ExpandedOpacity, content, now, controller.StatsDetailsOpen);
						break;
					case CardPanel.Call:
						_painters.Calls.DrawCallPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Tiles:
						_painters.Tiles.DrawPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Controls:
						_painters.Controls.DrawPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Launcher:
						{
							CaptureKind? captureKind = controller.ActiveCaptureKind;
							if (captureKind.HasValue)
							{
								CaptureKind capture = captureKind.GetValueOrDefault();
								var captureView = new Painters.CaptureViewState(controller.CaptureGridView, controller.CapturePosition,
									controller.CaptureTargetIndex, controller.SelectedCaptureIndex, controller.CaptureScrollOffset, controller.CaptureScrollTarget);
								_painters.Captures.DrawCapturePanel(canvas, panelBounds, controller.ExpandedOpacity, content, captureView, capture);
							}
							else
							{
								_painters.Launcher.DrawPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
							}
							break;
						}
					case CardPanel.Agents:
						_painters.Agents.DrawAgentsPanel(canvas, panelBounds, controller.ExpandedOpacity, content);
						break;
					case CardPanel.Proxy:
						_painters.Proxy.DrawPanel(canvas, panelBounds, controller.ExpandedOpacity,
							content.Proxy, content.ProxyListOpen, content.ProxyScroll, GetPanelPointer(), this);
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
			_painters.PanelTabs.Draw(canvas, panelBounds, controller, content.Launcher.Recording);
			_painters.LiveActivities.DrawPrivacyRow(canvas, panelBounds, controller.ExpandedOpacity, content, _painters.PanelTabs.TabStripLeft);
			if (!isExpanded)
			{
				_hitRegions.RemoveRange(hitsBeforePanel, _hitRegions.Count - hitsBeforePanel);
			}
		}
		if (!hud.Suppressed && controller.HudProgress > 0.001f)
		{
			int hudSaveCount = canvas.Save();
			try
			{
				_painters.Hud.Draw(canvas, islandBounds, controller, hud);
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
		if (!skipOuterClip && islandPath is null) _islandPaths.Mask.EndLayer(canvas, pathBounds, cornerRadius);
		canvas.Restore();
		if (_clearSurface)
		{
			_painters.Hud.DrawSparkles(canvas, islandBounds);
			if (Theme.Acrylic)
				_glassSurfaces.CaptureWindowShape(canvas, pathBounds, cornerRadius, islandPath, presence, false, false);
			return;
		}
		float edgeStrength = (useGlass ? (GetGlassEdgeStrength(islandBounds) * ((IsSideDocked() && IslandBackdrop is not null) ? 0.4f : 1f)) : 1f);
		if (!HighContrast && Theme.Name != "pureblack" && shownPrimary is IslandActivity.None or IslandActivity.Media)
			edgeStrength *= 1f - housing;
		var keyline = new IslandKeyline(Theme, useGlass, _lightSurface, edgeStrength, controller.Expansion, agentKeyline);
		_edgePaint.Color = keyline.ResolveDisplayed(content, previousPrimary, shownPrimary, primaryTransition, slotMorph,
			IslandKeyline.NeutralWeight(hud.Kind, controller.HudProgress));
		// The embedded island starts with a hairline and regains the full rim as it leaves the strip.
		float stroke = IslandKeyline.StrokeWidth;
		if (controller.CompactOverride is { } compact)
			stroke *= Math.Clamp(0.5f + (pathBounds.Height - compact.CompactHeight) / 16f, 0.5f, 1f);
		_edgePaint.StrokeWidth = stroke;
		float inset = stroke / 2f;
		SKRect innerBounds = SKRect.Inflate(pathBounds, -inset, -inset);
		float innerRadius = MathF.Max(0f, cornerRadius - inset);
		SKPath? path = _islandPaths.GetInnerEdgePath(innerBounds, innerRadius, notchFlare, Side);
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
		if (LightGarlandPainter.IsChristmasTheme(Theme) && islandSurface == IslandSurface.Theme && Side != IslandSide.Bottom && !IsSideDocked())
		{
			DrawGarlandFinish(canvas, islandBounds, cornerRadius, notchFlare);
		}
		_painters.Hud.DrawSparkles(canvas, islandBounds);
		if (NativeGlassBackdrop || Theme.Acrylic)
			_glassSurfaces.CaptureWindowShape(canvas, pathBounds, cornerRadius, islandPath, presence,
				Theme.Acrylic && useGlass, coveredByAlbum, _painters.Companion.VisualBounds);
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
