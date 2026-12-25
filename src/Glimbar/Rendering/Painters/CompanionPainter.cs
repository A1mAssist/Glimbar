using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Agents;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Protocol;
using Glimbar.Core.Rules;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class CompanionPainter(
	IIslandPaintContext context,
	AgentsPainter agents,
	IdlePainter idle,
	LiveActivitiesPainter liveActivities) : IslandPainterBase(context)
{
	internal readonly record struct FrameState(
		IslandMode Mode,
		float Presence,
		float CompactOpacity,
		IslandActivity PrimaryActivity,
		IslandActivity CompanionActivity,
		int ActivityRevision);

	internal readonly record struct ArtworkTransition(
		SKImage? Artwork,
		SKImage? OwnedArtwork,
		SKImage? OutgoingFlipArtwork,
		double TransitionStart,
		int TransitionDirection);

	private const float CompanionGap = 5f;
	private const float SlotMorphDuration = 0.28f;
	private static readonly SKColor DarkBackdrop = new(11, 11, 12);

	private readonly AgentsPainter _agents = agents;
	private readonly IdlePainter _idle = idle;
	private readonly LiveActivitiesPainter _liveActivities = liveActivities;
	private readonly SpringState _companionPresenceSpring = new(SpringSpec.FromResponse(0.3f, 0.82f));
	private readonly SKPaint _edgePaint = new()
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeWidth = 1f,
		Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 20)
	};
	private readonly SKPaint _presenceLayerPaint = new();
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
	private SKColor? _agentKeylineColor;
	private SKRect _companionRestBounds;
	private SKPoint _companionTuckPoint;
	private SKRect _companionVisualBounds;
	private float _companionVisualOpacity;
	private bool _companionVisualVisible;
	private SKPoint _companionHitCenter;
	private float _companionHitRadius;
	private bool _companionHitAvailable;

	internal SKPoint? Pointer { get; set; }
	internal IslandActivity PrimaryShown => _slotPrimaryShown;
	internal IslandActivity CompanionShown => _slotCompanionShown;
	internal IslandActivity PreviousPrimary => _previousSlotPrimary;
	internal IslandActivity PreviousCompanion => _previousSlotCompanion;
	internal SKRect VisualBounds => _companionVisualBounds;
	internal float VisualOpacity => _companionVisualOpacity;
	internal bool VisualVisible => _companionVisualVisible;

	private float CompanionDiameter => Side is IslandSide.Left or IslandSide.Right ? _metrics.SideCompactWidth : _metrics.CompactHeight;

	internal float GetShift()
	{
		float presence = Math.Clamp(_companionPresenceSpring.Position, 0f, 1f);
		return presence * (CompanionDiameter + CompanionGap) / 2f;
	}

	internal float GetSlotMorphProgress()
	{
		if (_slotMorphWaiting)
			return 0f;
		double elapsed = _animationClock - _slotMorphStartedAt;
		float duration = ReduceMotion ? 0.1f : SlotMorphDuration;
		float progress = Math.Clamp((float)(elapsed / duration), 0f, 1f);
		float offset = 1f - progress;
		return 1f - offset * offset * offset;
	}

	internal static float SlotOutWeight(float progress)
	{
		float value = Math.Clamp(1f - progress / 0.55f, 0f, 1f);
		return value * value * (3f - 2f * value);
	}

	internal static float SlotInWeight(float progress)
	{
		float value = Math.Clamp((progress - 0.28f) / 0.72f, 0f, 1f);
		return value * value * (3f - 2f * value);
	}

	internal void ResetHit()
	{
		_companionHitAvailable = false;
		_companionVisualVisible = false;
		_companionVisualOpacity = 0f;
	}

	internal bool ContainsHit(SKPoint point)
	{
		if (!_companionHitAvailable || _companionHitRadius <= 0f)
			return false;
		float dx = point.X - _companionHitCenter.X;
		float dy = point.Y - _companionHitCenter.Y;
		return dx * dx + dy * dy <= _companionHitRadius * _companionHitRadius;
	}

	internal void SyncWhileHidden(FrameState state)
	{
		bool show = state.Presence > 0.001f && state.Mode == IslandMode.Compact
			&& state.CompanionActivity != IslandActivity.None;
		_companionPresenceSpring.SnapTo(show ? 1f : 0f);
		_slotPrimaryShown = state.PrimaryActivity;
		_slotCompanionShown = state.CompanionActivity;
		_previousSlotPrimary = IslandActivity.None;
		_previousSlotCompanion = IslandActivity.None;
		_agentKeylineColor = null;
		_slotMorphStartedAt = double.NegativeInfinity;
		_slotMorphWaiting = false;
		_activityRevision = state.ActivityRevision;
		_companionRestBounds = default;
		_companionTuckPoint = default;
		ResetHit();
	}

	// Both slots show the same lead. Advance its tint only once, even during a swap.
	internal SKColor? UpdateAgentKeyline(in AgentsPanelState panel)
	{
		if (PrimaryShown != IslandActivity.Agent && CompanionShown != IslandActivity.Agent)
		{
			if (_agentKeylineColor.HasValue && GetSlotMorphProgress() >= 0.999f)
				_agentKeylineColor = null;
			return _agentKeylineColor;
		}
		if (panel.Lead is not { } lead)
			return _agentKeylineColor = null;

		SKColor target = _agents.GetAvatarColor(lead);
		if (ReduceMotion || _agentKeylineColor is not { } current || current == target)
			return _agentKeylineColor = target;

		_agentKeylineColor = EaseColorTowardsTarget(current, target, EaseIndicator(0f, 1f));
		if (_agentKeylineColor != target)
		{
			RequestAnimationFrameIfMotionEnabled();
			RequestRedraw();
		}
		return _agentKeylineColor;
	}

	internal void AdvanceAnimation(FrameState state)
	{
		int revision = state.ActivityRevision;
		if (revision != _activityRevision)
		{
			if (_activityRevision < 0)
			{
				_slotPrimaryShown = state.PrimaryActivity;
				_slotCompanionShown = state.CompanionActivity;
				_slotMorphStartedAt = double.NegativeInfinity;
				_slotMorphWaiting = false;
			}
			else
			{
				_previousSlotPrimary = _slotPrimaryShown;
				_previousSlotCompanion = _slotCompanionShown;
				_slotPrimaryShown = state.PrimaryActivity;
				_slotCompanionShown = state.CompanionActivity;
				_slotMorphWaiting = true;
			}
			_activityRevision = revision;
		}
		if (_slotMorphWaiting && state.CompactOpacity > 0.02f)
		{
			_slotMorphStartedAt = _animationClock;
			_slotMorphWaiting = false;
		}

		bool wantCompanion = state.Mode == IslandMode.Compact
			&& state.CompanionActivity != IslandActivity.None
			&& state.Presence > 0.01f
			&& state.CompactOpacity > 0.05f;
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
				RequestRedraw();
				Context.RequestAnimationFrame("CompanionLayout");
			}
		}
		if (GetSlotMorphProgress() < 0.999f)
		{
			RequestRedraw();
			Context.RequestAnimationFrame("SlotMorph");
		}
	}

	internal void DrawPrimaryCompactLayer(SKCanvas canvas, SKRect bounds, IslandActivity activity, float weight,
		MediaPainter mediaPainter, in MediaPaintState mediaState, MediaSnapshot media, in PanelContent content,
		DateTimeOffset now, double nowSeconds, bool mediaIdleFace)
	{
		if (weight <= 0.001f)
			return;
		float compactOpacity = mediaState.CompactOpacity;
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
						_idle.DrawIdleFace(canvas, bounds, compactOpacity, content, now);
					break;
				case IslandActivity.Media:
					if (!media.HasSession)
					{
						if (content.Idle.Face != IdleFaceKind.Empty)
							_idle.DrawIdleFace(canvas, bounds, compactOpacity, content, now);
						break;
					}
					if (mediaIdleFace && content.Idle.Face != IdleFaceKind.Empty)
						_idle.DrawIdleFace(canvas, bounds, compactOpacity, content, now);
					else
						mediaPainter.DrawCompactMedia(canvas, bounds, mediaState, media, nowSeconds);
					break;
				case IslandActivity.FocusTimer:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.None, content, nowSeconds);
					else
						_liveActivities.DrawTimerPill(canvas, bounds, compactOpacity, content);
					break;
				case IslandActivity.Call:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.Call, content, nowSeconds);
					else
						_liveActivities.DrawCallStatusRow(canvas, bounds, compactOpacity, content);
					break;
				case IslandActivity.Recording:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.Recording, content, nowSeconds);
					else
						_liveActivities.DrawRecordingStatusRow(canvas, bounds, compactOpacity, content, nowSeconds);
					break;
				case IslandActivity.Download:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.Download, content, nowSeconds);
					else
						_liveActivities.DrawDownloadStatusRow(canvas, bounds, compactOpacity, content, nowSeconds);
					break;
				case IslandActivity.Export:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.Export, content, nowSeconds);
					else
						_liveActivities.DrawExportStatusRow(canvas, bounds, compactOpacity, content);
					break;
				case IslandActivity.Agent:
					if (Side is IslandSide.Left or IslandSide.Right)
						_liveActivities.DrawSideLiveActivity(canvas, bounds, compactOpacity, LiveActivity.Agent, content, nowSeconds);
					else
						_agents.DrawAgentPill(canvas, bounds, compactOpacity, content, nowSeconds);
					break;
			}
		}
		finally
		{
			if (layer)
				canvas.Restore();
			canvas.RestoreToCount(saveCount);
		}
	}

	internal void Draw(SKCanvas canvas, SKRect primaryBounds, IslandMode mode, float islandPresence,
		IslandActivity companionActivity, IslandSurface surface, in PanelContent content, double nowSeconds,
		SKPoint? panelPointer, ArtworkTransition artworkTransition, float expansion)
	{
		ResetHit();
		float presence = _companionPresenceSpring.Position;
		if (presence <= 0.005f || islandPresence <= 0.001f)
			return;
		IslandActivity newActivity = _slotCompanionShown;
		IslandActivity oldActivity = _previousSlotCompanion;
		if (newActivity == IslandActivity.None && oldActivity == IslandActivity.None)
			return;

		float diameter = CompanionDiameter;
		bool compact = mode == IslandMode.Compact && companionActivity != IslandActivity.None;
		SKRect rest = GetCompanionDockBounds(primaryBounds);
		SKPoint tuck;
		if (compact)
		{
			_companionRestBounds = rest;
			tuck = Side is IslandSide.Left or IslandSide.Right
				? new SKPoint(primaryBounds.MidX, primaryBounds.Bottom - diameter * 0.3f)
				: new SKPoint(primaryBounds.Right - diameter * 0.3f, primaryBounds.MidY);
			_companionTuckPoint = tuck;
		}
		else if (_companionRestBounds.IsEmpty)
		{
			_companionRestBounds = rest;
			tuck = Side is IslandSide.Left or IslandSide.Right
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
		float visualOpacity = placed * islandPresence;
		if (visualOpacity <= 0.003f)
			return;

		SKRect hoverBounds = SKRect.Inflate(rest, 3f, 3f);
		bool hovered = compact && panelPointer is { } hoverPoint && hoverBounds.Contains(hoverPoint);
		float hover = GetHitAlpha(IslandHit.Companion, hovered);
		bool pressed = PressedHit.Kind == IslandHit.Companion && panelPointer is { } pressPoint && hoverBounds.Contains(pressPoint);
		float press = GetHitScale(IslandHit.Companion, pressed);
		float bounce = Context.GetPressBounce(IslandHit.Companion);
		if (IsAnimationPending(hover, hovered ? 1f : 0f) || IsAnimationPending(press, pressed ? 1f : 0f) || bounce != 0f)
		{
			if (!ReduceMotion)
				Context.RequestAnimationFrame("CompanionPress");
			RequestRedraw();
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
				if (surface == IslandSurface.Clear)
					return;
				bool useBlackBackdrop = surface == IslandSurface.Black;
				bool useGlass = Theme.Glass && surface == IslandSurface.Theme;
				ChromaFinish? chroma = surface == IslandSurface.Theme ? Theme.Chroma : null;
				if (surface != IslandSurface.Theme)
					Context.UseDarkSurface();
				if ((!useGlass || !Context.TryDrawUncachedGlassSurface(canvas, path, bounds, radius))
					&& (chroma is null || !Context.TryDrawUncachedChromaSurface(canvas, path, bounds, radius, chroma)))
				{
					_fillPaint.Color = useBlackBackdrop ? DarkBackdrop : Theme.Pill;
					canvas.DrawPath(path, _fillPaint);
					if (useGlass)
						Context.DrawGlassHighlight(canvas, path, bounds);
				}

				int contentSave = canvas.Save();
				try
				{
					canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
					float morph = GetSlotMorphProgress();
					if (oldActivity != IslandActivity.None && oldActivity != newActivity)
					{
						canvas.Save();
						bool vertical = Side is IslandSide.Left or IslandSide.Right;
						canvas.Translate(vertical ? 0f : -3f * (1f - morph), vertical ? -3f * (1f - morph) : 0f);
						DrawCompanionContent(canvas, bounds, oldActivity, SlotOutWeight(morph), artworkTransition, content, nowSeconds);
						canvas.Restore();
					}
					if (newActivity != IslandActivity.None)
					{
						canvas.Save();
						bool vertical = Side is IslandSide.Left or IslandSide.Right;
						canvas.Translate(vertical ? 0f : 3f * (1f - morph), vertical ? 3f * (1f - morph) : 0f);
						float newWeight = oldActivity != IslandActivity.None && oldActivity != newActivity ? SlotInWeight(morph) : 1f;
						DrawCompanionContent(canvas, bounds, newActivity, newWeight, artworkTransition, content, nowSeconds);
						canvas.Restore();
					}
				}
				finally
				{
					canvas.RestoreToCount(contentSave);
				}

				float edgeStrength = Context.GetGlassEdgeStrength(bounds);
				var keyline = new IslandKeyline(Theme, useGlass, surface == IslandSurface.Theme && Theme.LightSurface, edgeStrength, expansion, _agentKeylineColor);
				_edgePaint.Color = keyline.ResolveDisplayed(content, oldActivity, newActivity,
					oldActivity != IslandActivity.None && oldActivity != newActivity, GetSlotMorphProgress());
				_edgePaint.StrokeWidth = IslandKeyline.StrokeWidth;
				SKRect edgeBounds = SKRect.Inflate(bounds, -IslandKeyline.Inset, -IslandKeyline.Inset);
				SKPath edgePath = GetOrCreateCompanionPath(ref _companionEdgePath, ref _companionEdgePathKey, edgeBounds, MathF.Max(0f, radius - IslandKeyline.Inset));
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
		ArtworkTransition artworkTransition, in PanelContent content, double nowSeconds)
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
					SKImage? cover = artworkTransition.OwnedArtwork ?? artworkTransition.Artwork;
					if (!ReduceMotion)
					{
						double elapsed = _animationClock - artworkTransition.TransitionStart;
						if (artworkTransition.TransitionDirection != 0 && elapsed >= 0.0 && elapsed < 0.44)
						{
							cover = elapsed < 0.18 ? artworkTransition.OutgoingFlipArtwork : (artworkTransition.OwnedArtwork ?? artworkTransition.Artwork);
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
					ApplyTrackFlipTransform(canvas, artworkBounds, GetTrackFlipAngle(artworkTransition));
					ClipRoundRect(canvas, artworkBounds, artworkRadius);
					canvas.DrawImage(cover, GetAspectFillRect(cover, artworkBounds), MipmapSampling,
						GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
					canvas.Restore();
					break;
				}
			case IslandActivity.FocusTimer:
				{
					FocusTimer timer = content.Timer;
					IconPainter.DrawCenteredIcon(canvas, timer.IsPaused ? GlimbarIcon.Pause : GlimbarIcon.Timer,
						centerX, centerY, diameter * 0.46f, foreground);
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
						? IslandPaintColors.WaitingAmber : GetAccentColor();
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
							RequestRedraw();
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
						_agents.DrawAgentAvatar(canvas, avatar, agent, false, opacity, false);
						if (agent.State == AgentState.Working)
						{
							_fillPaint.Color = _agents.GetAgentStateColor(agent.State, opacity);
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

	private SKColor GetTrackBackgroundColor() => GetContrastColor().WithAlpha(51);

	private SKRect GetCompanionDockBounds(SKRect primaryBounds)
	{
		float diameter = CompanionDiameter;
		return Side is IslandSide.Left or IslandSide.Right
			? SKRect.Create(primaryBounds.MidX - diameter / 2f, primaryBounds.Bottom + CompanionGap, diameter, diameter)
			: SKRect.Create(primaryBounds.Right + CompanionGap, primaryBounds.MidY - diameter / 2f, diameter, diameter);
	}

	private static SKPath GetOrCreateCompanionPath(ref SKPath? path, ref (SKRect Rect, float Radius) key, SKRect bounds, float radius)
	{
		if (path != null && key == (bounds, radius))
			return path;
		SKPath updated = BuildRoundedRectPath(bounds, radius);
		path?.Dispose();
		path = updated;
		key = (bounds, radius);
		return path;
	}

	private static SKPath BuildRoundedRectPath(SKRect bounds, float radius)
	{
		using var path = new SKPathBuilder();
		path.AddRoundRect(bounds, radius, radius);
		return path.Detach();
	}

	private void ApplyTrackFlipTransform(SKCanvas canvas, SKRect bounds, float angle)
	{
		if (angle == 0f)
		{
			return;
		}
		float midX = bounds.MidX;
		float midY = bounds.MidY;
		float radians = angle * MathF.PI / 180f;
		// The old fixed depth was tuned for the 74px expanded cover.
		float depth = MathF.Max(1f, 260f * bounds.Width / _metrics.ExpandedArtSize);
		SKMatrix matrix = new SKMatrix(MathF.Cos(radians), 0f, 0f, 0f, 1f, 0f, (0f - MathF.Sin(radians)) / depth, 0f, 1f);
		canvas.Concat(SKMatrix.CreateTranslation(midX, midY).PreConcat(matrix)
			.PreConcat(SKMatrix.CreateTranslation(0f - midX, 0f - midY)));
	}

	private float GetTrackFlipAngle(ArtworkTransition transition)
	{
		double elapsed = _animationClock - transition.TransitionStart;
		if (elapsed < 0.0 || elapsed >= 0.44)
		{
			return 0f;
		}
		if (elapsed < 0.18)
		{
			float exitProgress = (float)(elapsed / 0.18);
			return (float)transition.TransitionDirection * 90f * exitProgress * exitProgress;
		}
		float entryProgress = (float)((elapsed - 0.18) / 0.26);
		return (float)(-transition.TransitionDirection) * 90f * (1f - EaseOutBack(entryProgress));
	}

	private static float EaseOutBack(float progress)
	{
		float offset = progress - 1f;
		return 1f + 2.1f * offset * offset * offset + 1.1f * offset * offset;
	}

	internal override void DisposeResources()
	{
		_companionPath?.Dispose();
		_companionPath = null;
		_companionEdgePath?.Dispose();
		_companionEdgePath = null;
		_presenceLayerPaint.Dispose();
		_edgePaint.Dispose();
	}
}
