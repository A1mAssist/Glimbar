using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Core.Rules;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private const float CompanionGap = 5f;
	private const float SlotMorphDuration = 0.28f;

	private readonly SpringState _companionPresenceSpring = new(SpringSpec.FromResponse(0.3f, 0.82f));
	private SKPath? _companionPath;
	private SKPath? _companionEdgePath;
	private (SKRect Rect, float Radius) _companionPathKey;
	private (SKRect Rect, float Radius) _companionEdgePathKey;
	private int _activityRevision = -1;
	private IslandActivity _slotPrimaryShown = IslandActivity.None;
	private IslandActivity _slotCompanionShown = IslandActivity.None;
	private IslandActivity _previousSlotPrimary = IslandActivity.None;
	private IslandActivity _previousSlotCompanion = IslandActivity.None;
	private double _slotMorphStartedAt = double.NegativeInfinity;
	private bool _slotMorphWaiting;
	private SKRect _companionRestBounds;
	private SKPoint _companionTuckPoint;
	private SKRect _companionVisualBounds;
	private float _companionVisualOpacity;
	private bool _companionVisualVisible;
	private SKPoint _companionHitCenter;
	private float _companionHitRadius;
	private bool _companionHitAvailable;

	public SKPoint? CompanionPointer { get; set; }

	private float GetCompanionShift()
	{
		float presence = Math.Clamp(_companionPresenceSpring.Position, 0f, 1f);
		return presence * (CompanionDiameter + CompanionGap) / 2f;
	}

	private float GetSlotMorphProgress()
	{
		if (_slotMorphWaiting)
			return 0f;
		double elapsed = _animationClock - _slotMorphStartedAt;
		float duration = ReduceMotion ? 0.1f : SlotMorphDuration;
		float progress = Math.Clamp((float)(elapsed / duration), 0f, 1f);
		float offset = 1f - progress;
		return 1f - offset * offset * offset;
	}

	private static float SlotOutWeight(float progress)
	{
		float value = Math.Clamp(1f - progress / 0.55f, 0f, 1f);
		return value * value * (3f - 2f * value);
	}

	private static float SlotInWeight(float progress)
	{
		float value = Math.Clamp((progress - 0.28f) / 0.72f, 0f, 1f);
		return value * value * (3f - 2f * value);
	}

	private void ResetCompanionHit()
	{
		_companionHitAvailable = false;
		_companionVisualVisible = false;
		_companionVisualOpacity = 0f;
	}

	private bool IsPointInCompanion(SKPoint point)
	{
		if (!_companionHitAvailable || _companionHitRadius <= 0f)
			return false;
		float dx = point.X - _companionHitCenter.X;
		float dy = point.Y - _companionHitCenter.Y;
		return dx * dx + dy * dy <= _companionHitRadius * _companionHitRadius;
	}

	internal void SyncCompanionWhileHidden(CardPanelController controller)
	{
		bool show = controller.Presence > 0.001f && controller.Mode == IslandMode.Compact
			&& controller.CompanionActivity != IslandActivity.None;
		_companionPresenceSpring.SnapTo(show ? 1f : 0f);
		_slotPrimaryShown = controller.PrimaryActivity;
		_slotCompanionShown = controller.CompanionActivity;
		_previousSlotPrimary = IslandActivity.None;
		_previousSlotCompanion = IslandActivity.None;
		_slotMorphStartedAt = double.NegativeInfinity;
		_slotMorphWaiting = false;
		_activityRevision = controller.ActivityRevision;
		_companionRestBounds = default;
		_companionTuckPoint = default;
		ResetCompanionHit();
	}

	private SKPath GetOrCreateCompanionPath(ref SKPath? path, ref (SKRect Rect, float Radius) key, SKRect bounds, float radius)
	{
		if (path != null && key == (bounds, radius))
			return path;
		SKPath updated = BuildRoundedRectPath(bounds, radius, 0f);
		path?.Dispose();
		path = updated;
		key = (bounds, radius);
		return path;
	}

	private bool TryDrawCompanionGlassSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius)
	{
		GlassBackdrop? backdrop = IslandBackdrop;
		if (backdrop is null)
			return false;
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, 0f);
		float rimStrength = GetGlassEdgeStrength(bounds) * (IsSideDocked() ? 0.5f : 1f);
		using SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, deviceBounds, radiusPixels, scale,
			Theme.Pill, WindowOrigin, flarePixels, edge, Side, rimStrength);
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}

	private bool TryDrawCompanionChromaSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius, ChromaFinish finish)
	{
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, 0f);
		float rimWidth = ChromaShader.GetRimWidth(canvas.TotalMatrix.MapRect(bounds), scale);
		using SKShader? shader = ChromaShader.CreateShader(finish, deviceBounds, radiusPixels, scale, flarePixels, edge, Side, rimWidth);
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}

	private void AdvanceCompanionAnimation(CardPanelController controller)
	{
		int revision = controller.ActivityRevision;
		if (revision != _activityRevision)
		{
			if (_activityRevision < 0)
			{
				_slotPrimaryShown = controller.PrimaryActivity;
				_slotCompanionShown = controller.CompanionActivity;
				_slotMorphStartedAt = double.NegativeInfinity;
				_slotMorphWaiting = false;
			}
			else
			{
				_previousSlotPrimary = _slotPrimaryShown;
				_previousSlotCompanion = _slotCompanionShown;
				_slotPrimaryShown = controller.PrimaryActivity;
				_slotCompanionShown = controller.CompanionActivity;
				_slotMorphWaiting = true;
			}
			_activityRevision = revision;
		}
		if (_slotMorphWaiting && controller.CompactOpacity > 0.02f)
		{
			_slotMorphStartedAt = _animationClock;
			_slotMorphWaiting = false;
		}

		bool wantCompanion = controller.Mode == IslandMode.Compact
			&& controller.CompanionActivity != IslandActivity.None
			&& controller.Presence > 0.01f
			&& controller.CompactOpacity > 0.05f;
		float target = wantCompanion ? 1f : 0f;
		if (ReduceMotion)
		{
			_companionPresenceSpring.SnapTo(target);
		}
		else
		{
			_companionPresenceSpring.SetTarget(target);
			if (!_companionPresenceSpring.IsSettled)
			{
				_companionPresenceSpring.Step(_frameDeltaSeconds);
				NeedsRedraw = true;
				RequestAnimationFrame("CompanionLayout");
			}
		}
		if (GetSlotMorphProgress() < 0.999f)
		{
			NeedsRedraw = true;
			RequestAnimationFrame("SlotMorph");
		}
	}

	private void DrawPrimaryCompactLayer(SKCanvas canvas, SKRect bounds, CardPanelController controller,
		IslandActivity activity, float weight, MediaSnapshot media, SKImage? artwork, PanelContent content,
		DateTimeOffset now, double nowSeconds, bool registerHits, bool mediaIdleFace = false)
	{
		if (weight <= 0.001f)
			return;
		int hitsBefore = _hitRegions.Count;
		int saveCount = canvas.Save();
		bool layer = weight < 0.999f;
		try
		{
			if (layer)
			{
				_presenceLayerPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)Math.Clamp((int)MathF.Round(weight * 255f), 0, 255));
				canvas.SaveLayer(_presenceLayerPaint);
			}
			switch (activity)
			{
				case IslandActivity.None:
					if (content.Idle.Face != IdleFaceKind.Empty)
						_painters.Idle.DrawIdleFace(canvas, bounds, controller.CompactOpacity, content, now);
					break;
				case IslandActivity.Media:
					if (!media.HasSession)
					{
						if (content.Idle.Face != IdleFaceKind.Empty)
							_painters.Idle.DrawIdleFace(canvas, bounds, controller.CompactOpacity, content, now);
						break;
					}
					if (mediaIdleFace && content.Idle.Face != IdleFaceKind.Empty)
						_painters.Idle.DrawIdleFace(canvas, bounds, controller.CompactOpacity, content, now);
					else
						DrawCompactMedia(canvas, bounds, controller, media, content, nowSeconds);
					break;
				case IslandActivity.FocusTimer:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.None, content, nowSeconds);
					else
						_painters.LiveActivities.DrawTimerPill(canvas, bounds, controller.CompactOpacity, content);
					break;
				case IslandActivity.Call:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.Call, content, nowSeconds);
					else
						_painters.LiveActivities.DrawCallStatusRow(canvas, bounds, controller.CompactOpacity, content);
					break;
				case IslandActivity.Recording:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.Recording, content, nowSeconds);
					else
						_painters.LiveActivities.DrawRecordingStatusRow(canvas, bounds, controller.CompactOpacity, content, nowSeconds);
					break;
				case IslandActivity.Download:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.Download, content, nowSeconds);
					else
						_painters.LiveActivities.DrawDownloadStatusRow(canvas, bounds, controller.CompactOpacity, content, nowSeconds);
					break;
				case IslandActivity.Export:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.Export, content, nowSeconds);
					else
						_painters.LiveActivities.DrawExportStatusRow(canvas, bounds, controller.CompactOpacity, content);
					break;
				case IslandActivity.Agent:
					if (IsSideDocked())
						_painters.LiveActivities.DrawSideLiveActivity(canvas, bounds, controller.CompactOpacity, LiveActivity.Agent, content, nowSeconds);
					else
						_painters.Agents.DrawAgentPill(canvas, bounds, controller.CompactOpacity, content, nowSeconds);
					break;
			}
		}
		finally
		{
			if (layer)
				canvas.Restore();
			if (!registerHits && _hitRegions.Count > hitsBefore)
				_hitRegions.RemoveRange(hitsBefore, _hitRegions.Count - hitsBefore);
			canvas.RestoreToCount(saveCount);
		}
	}

	private void DrawCompanion(SKCanvas canvas, SKRect primaryBounds, CardPanelController controller,
		SKImage? artwork, PanelContent content, double nowSeconds)
	{
		ResetCompanionHit();
		float presence = _companionPresenceSpring.Position;
		if (presence <= 0.005f || controller.Presence <= 0.001f)
			return;
		IslandActivity newActivity = _slotCompanionShown;
		IslandActivity oldActivity = _previousSlotCompanion;
		if (newActivity == IslandActivity.None && oldActivity == IslandActivity.None)
			return;

		float diameter = CompanionDiameter;
		bool compact = controller.Mode == IslandMode.Compact && controller.CompanionActivity != IslandActivity.None;
		SKRect rest = GetCompanionDockBounds(primaryBounds);
		SKPoint tuck;
		if (compact)
		{
			_companionRestBounds = rest;
			tuck = IsSideDocked()
				? new SKPoint(primaryBounds.MidX, primaryBounds.Bottom - diameter * 0.3f)
				: new SKPoint(primaryBounds.Right - diameter * 0.3f, primaryBounds.MidY);
			_companionTuckPoint = tuck;
		}
		else if (_companionRestBounds.IsEmpty)
		{
			_companionRestBounds = rest;
			tuck = IsSideDocked()
				? new SKPoint(primaryBounds.MidX, primaryBounds.Bottom - diameter * 0.3f)
				: new SKPoint(primaryBounds.Right - diameter * 0.3f, primaryBounds.MidY);
			_companionTuckPoint = tuck;
		}
		else
		{
			tuck = _companionTuckPoint;
		}
		SKPoint dock = compact
			? new SKPoint(rest.MidX, rest.MidY)
			: new SKPoint(_companionRestBounds.MidX, _companionRestBounds.MidY);
		float placed = Math.Clamp(presence, 0f, 1f);
		SKPoint center = new(tuck.X + (dock.X - tuck.X) * placed, tuck.Y + (dock.Y - tuck.Y) * placed);
		float visualOpacity = placed * controller.Presence;
		if (visualOpacity <= 0.003f)
			return;

		SKPoint? pointer = CompanionPointer is { } stagePointer
			? ToPanelPoint(stagePointer.X, stagePointer.Y)
			: null;
		SKRect hoverBounds = SKRect.Inflate(rest, 3f, 3f);
		bool hovered = compact && pointer is { } hoverPoint && hoverBounds.Contains(hoverPoint);
		float hover = GetHitAlpha(IslandHit.Companion, hovered);
		bool pressed = PressedHit.Kind == IslandHit.Companion && pointer is { } pressPoint && hoverBounds.Contains(pressPoint);
		float press = GetHitScale(IslandHit.Companion, pressed);
		float bounce = GetPressBounce(IslandHit.Companion);
		if (IsAnimationPending(hover, hovered ? 1f : 0f) || IsAnimationPending(press, pressed ? 1f : 0f) || bounce != 0f)
		{
			if (!ReduceMotion)
				RequestAnimationFrame("CompanionPress");
			NeedsRedraw = true;
		}

		float scale = (0.58f + 0.42f * placed) * (1f + 0.055f * hover - 0.09f * press + 0.05f * bounce);
		scale = MathF.Max(0.2f, scale);
		SKRect bounds = SKRect.Create(center.X - diameter / 2f, center.Y - diameter / 2f, diameter, diameter);
		float visualDiameter = diameter * scale;
		_companionVisualBounds = SKRect.Create(center.X - visualDiameter / 2f, center.Y - visualDiameter / 2f, visualDiameter, visualDiameter);
		_companionVisualOpacity = visualOpacity;
		_companionVisualVisible = visualOpacity > 0.01f;
		_companionHitCenter = center;
		_companionHitRadius = visualDiameter / 2f;
		_companionHitAvailable = compact && placed > 0.08f;

		float radius = diameter / 2f;
		SKPath path = GetOrCreateCompanionPath(ref _companionPath, ref _companionPathKey, bounds, radius);
		int saveCount = canvas.Save();
		try
		{
			canvas.Translate(center.X, center.Y);
			canvas.Scale(scale, scale);
			canvas.Translate(-center.X, -center.Y);
			bool layer = placed < 0.999f;
			if (layer)
			{
				_presenceLayerPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)Math.Clamp((int)MathF.Round(placed * 255f), 0, 255));
				canvas.SaveLayer(_presenceLayerPaint);
			}
			try
			{
				IslandSurface surface = ResolveIslandSurface(controller);
				if (surface == IslandSurface.Clear)
					return;
				bool useBlackBackdrop = surface == IslandSurface.Black;
				bool useGlass = Theme.Glass && surface == IslandSurface.Theme;
				ChromaFinish? chroma = surface == IslandSurface.Theme ? Theme.Chroma : null;
				if (surface != IslandSurface.Theme)
					_lightSurface = false;
				if ((!useGlass || !TryDrawCompanionGlassSurface(canvas, path, bounds, radius))
					&& (chroma is null || !TryDrawCompanionChromaSurface(canvas, path, bounds, radius, chroma)))
				{
					_fillPaint.Color = useBlackBackdrop ? _darkBackdrop : Theme.Pill;
					canvas.DrawPath(path, _fillPaint);
					if (useGlass)
						DrawGlassHighlight(canvas, path, bounds);
				}

				int contentSave = canvas.Save();
				try
				{
					canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
					float morph = GetSlotMorphProgress();
					if (oldActivity != IslandActivity.None && oldActivity != newActivity)
					{
						canvas.Save();
						canvas.Translate(IsSideDocked() ? 0f : -3f * (1f - morph), IsSideDocked() ? -3f * (1f - morph) : 0f);
						DrawCompanionContent(canvas, bounds, oldActivity, SlotOutWeight(morph), artwork, content, nowSeconds);
						canvas.Restore();
					}
					if (newActivity != IslandActivity.None)
					{
						canvas.Save();
						canvas.Translate(IsSideDocked() ? 0f : 3f * (1f - morph), IsSideDocked() ? 3f * (1f - morph) : 0f);
						float newWeight = oldActivity != IslandActivity.None && oldActivity != newActivity ? SlotInWeight(morph) : 1f;
						DrawCompanionContent(canvas, bounds, newActivity, newWeight, artwork, content, nowSeconds);
						canvas.Restore();
					}
				}
				finally
				{
					canvas.RestoreToCount(contentSave);
				}

				float edgeStrength = GetGlassEdgeStrength(bounds);
				_edgePaint.Color = Theme.Edge is { } edge && (useGlass || !Theme.Glass)
					? edge.WithAlpha((byte)((useGlass ? 102 : 76) * edgeStrength))
					: SKColors.White.WithAlpha((byte)((useGlass ? 46 : 20) * edgeStrength));
				SKRect edgeBounds = SKRect.Inflate(bounds, -0.5f, -0.5f);
				SKPath edgePath = GetOrCreateCompanionPath(ref _companionEdgePath, ref _companionEdgePathKey, edgeBounds, MathF.Max(0f, radius - 0.5f));
				canvas.DrawPath(edgePath, _edgePaint);
			}
			finally
			{
				if (layer)
					canvas.Restore();
			}
		}
		finally
		{
			canvas.RestoreToCount(saveCount);
		}
	}

	private void DrawCompanionContent(SKCanvas canvas, SKRect bounds, IslandActivity activity, float opacity,
		SKImage? artwork, PanelContent content, double nowSeconds)
	{
		if (opacity <= 0.001f)
			return;
		float centerX = bounds.MidX;
		float centerY = bounds.MidY;
		float diameter = bounds.Width;
		SKColor foreground = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		switch (activity)
		{
			case IslandActivity.Media:
				{
					SKImage? cover = _ownedArtwork ?? artwork;
					if (!ReduceMotion)
					{
						double elapsed = _animationClock - _trackTransitionStart;
						if (_trackTransitionDirection != 0 && elapsed >= 0.0 && elapsed < 0.44)
						{
							cover = elapsed < 0.18 ? _outgoingFlipArtwork : (_ownedArtwork ?? artwork);
						}
					}
					if (cover is null)
					{
						IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, centerX, centerY, diameter * 0.42f,
							foreground.WithAlpha((byte)(230f * opacity)));
						break;
					}
					// A circular companion needs more optical inset than the pill's left cap.
					float artworkSize = MathF.Min(_metrics.CompactArtSize, diameter * 0.6f);
					SKRect artworkBounds = SKRect.Create(centerX - artworkSize / 2f, centerY - artworkSize / 2f, artworkSize, artworkSize);
					float artworkRadius = ScaleByPanelFactor(_metrics.CompactArtRadius);
					canvas.Save();
					ApplyTrackFlipTransform(canvas, artworkBounds, GetTrackFlipAngle());
					ClipRoundRect(canvas, artworkBounds, artworkRadius);
					canvas.DrawImage(cover, GetAspectFillRect(cover, artworkBounds), _mipmapSampling,
						GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
					canvas.Restore();
					break;
				}
			case IslandActivity.FocusTimer:
				{
					FocusTimer timer = content.Timer;
					_painters.LiveActivities.DrawCircularTimerProgress(canvas, centerX, centerY, diameter / 2f - 3.2f,
						timer.GetProgress(content.TimerNow), opacity, timer.Phase == TimerPhase.Break);
					IconPainter.DrawCenteredIcon(canvas, timer.IsPaused ? GlimbarIcon.Pause : GlimbarIcon.Timer,
						centerX, centerY, diameter * 0.36f, foreground);
					break;
				}
			case IslandActivity.Call:
				{
					CallState call = content.Call;
					SKColor tone = (call.Muted ? _dangerRed : _successGreen).WithAlpha((byte)(220f * opacity));
					_hairlineStrokePaint.StrokeWidth = 1.6f;
					_hairlineStrokePaint.Color = tone;
					canvas.DrawCircle(centerX, centerY, diameter / 2f - 2.5f, _hairlineStrokePaint);
					IconPainter.DrawCenteredIcon(canvas, call.Muted ? GlimbarIcon.MicOff : GlimbarIcon.Phone,
						centerX, centerY, diameter * 0.4f, foreground);
					break;
				}
			case IslandActivity.Recording:
				{
					float pulse = ReduceMotion ? 1f : 0.78f + 0.22f * MathF.Abs(MathF.Sin((float)nowSeconds * MathF.PI));
					_fillPaint.Color = _dangerRed.WithAlpha((byte)(80f * opacity * pulse));
					canvas.DrawCircle(centerX, centerY, diameter * 0.27f * (0.8f + 0.2f * pulse), _fillPaint);
					_fillPaint.Color = _dangerRed.WithAlpha((byte)(255f * opacity * pulse));
					canvas.DrawCircle(centerX, centerY, diameter * 0.14f, _fillPaint);
					break;
				}
			case IslandActivity.Download or IslandActivity.Export:
				{
					SKColor accent = (activity == IslandActivity.Download && content.Downloads.Count > 0 && content.Downloads[0].IsStalled)
						? _waitingAmber : GetAccentColor();
					float ringRadius = diameter / 2f - 3.2f;
					_hairlineStrokePaint.StrokeWidth = 2.4f;
					_hairlineStrokePaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(60f * opacity));
					canvas.DrawCircle(centerX, centerY, ringRadius, _hairlineStrokePaint);
					float? fraction = activity == IslandActivity.Download ? content.DownloadFraction : null;
					if (fraction is float progress)
					{
						_hairlineStrokePaint.Color = accent.WithAlpha((byte)(255f * opacity));
						canvas.DrawArc(SKRect.Create(centerX - ringRadius, centerY - ringRadius, ringRadius * 2f, ringRadius * 2f),
							-90f, 360f * Math.Clamp(progress, 0f, 1f), useCenter: false, _hairlineStrokePaint);
					}
					else if (!(activity == IslandActivity.Download && content.Downloads.Count > 0 && content.Downloads[0].IsStalled))
					{
						float angle = ReduceMotion ? 0f : (float)(nowSeconds * 210.0 % 360.0);
						_hairlineStrokePaint.Color = accent.WithAlpha((byte)(255f * opacity));
						canvas.DrawArc(SKRect.Create(centerX - ringRadius, centerY - ringRadius, ringRadius * 2f, ringRadius * 2f),
							angle, 112f, useCenter: false, _hairlineStrokePaint);
						if (!ReduceMotion)
						{
							RequestAnimationFrameIfMotionEnabled("TransferCompanion");
							NeedsRedraw = true;
						}
					}
					IconPainter.DrawCenteredIcon(canvas, activity == IslandActivity.Download ? GlimbarIcon.Download : GlimbarIcon.Video,
						centerX, centerY, diameter * 0.36f, foreground);
					break;
				}
			case IslandActivity.Agent:
				{
					AgentSession? agent = content.Agents.Lead;
					if (agent is not null)
					{
						float avatarSize = diameter * 0.64f;
						SKRect avatar = SKRect.Create(centerX - avatarSize / 2f, centerY - avatarSize / 2f, avatarSize, avatarSize);
						_painters.Agents.DrawAgentAvatar(canvas, avatar, agent, false, opacity, false);
						if (agent.State == AgentState.Working)
						{
							_fillPaint.Color = _painters.Agents.GetAgentStateColor(agent.State, opacity);
							canvas.DrawCircle(centerX + diameter * 0.22f, centerY + diameter * 0.22f, diameter * 0.075f, _fillPaint);
						}
					}
					else
					{
						IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Cpu, centerX, centerY, diameter * 0.4f, foreground);
					}
					break;
				}
		}
	}
}
