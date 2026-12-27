using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Agents;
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
		float AnimationSpeed,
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

	private const float SlotMorphDuration = 0.28f;
	private static readonly SKColor DarkBackdrop = new(11, 11, 12);

	private readonly AgentsPainter _agents = agents;
	private readonly IdlePainter _idle = idle;
	private readonly LiveActivitiesPainter _liveActivities = liveActivities;
	private readonly SKPaint _edgePaint = new()
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeWidth = 1f,
		Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 20)
	};
	private readonly SKPaint _presenceLayerPaint = new();
	private SKPath? _companionPath;
	private int _activityRevision = -1;
	private IslandActivity _slotPrimaryShown = IslandActivity.None;
	private IslandActivity _slotCompanionShown = IslandActivity.None;
	private IslandActivity _previousSlotPrimary = IslandActivity.None;
	private IslandActivity _previousSlotCompanion = IslandActivity.None;
	private float _slotMorphElapsed = SlotMorphDuration;
	private bool _slotMorphWaiting;
	private SKColor? _agentKeylineColor;
	private bool _companionHitAvailable;

	internal SKPoint? Pointer { get; set; }
	internal IslandActivity PrimaryShown => _slotPrimaryShown;
	internal IslandActivity CompanionShown => _slotCompanionShown;
	internal IslandActivity PreviousPrimary => _previousSlotPrimary;
	internal IslandActivity PreviousCompanion => _previousSlotCompanion;
	internal SKRect VisualBounds { get; private set; }
	internal float VisualOpacity { get; private set; }

	private float CompanionDiameter => Side is IslandSide.Left or IslandSide.Right ? _metrics.SideCompactWidth : _metrics.CompactHeight;

	internal SKRect GetLayout(SKRect primary, CardPanelController controller)
	{
		float distance = controller.CompanionSeparation;
		if (distance <= 0f) return default;
		bool side = Side is IslandSide.Left or IslandSide.Right;
		float thickness = MathF.Min(controller.CompanionDiameter, side ? primary.Width : primary.Height);
		float span = MathF.Min(controller.CompactSpan, side ? primary.Height : primary.Width);
		float along = (span - controller.CompanionDiameter) / 2f + distance;
		float x = !side ? primary.MidX + along : Side == IslandSide.Left ? primary.Left + thickness / 2f : primary.Right - thickness / 2f;
		float y = side ? primary.MidY + along : Side == IslandSide.Bottom ? primary.Bottom - thickness / 2f : primary.Top + thickness / 2f;
		float size = thickness * (0.6f + 0.4f * distance / controller.CompanionTravel);
		return SKRect.Create(x - size / 2f, y - size / 2f, size, size);
	}

	internal float GetSlotMorphProgress()
	{
		if (_slotMorphWaiting)
			return 0f;
		float progress = Math.Clamp(_slotMorphElapsed / SlotMorphDuration, 0f, 1f);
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
		VisualBounds = default;
		VisualOpacity = 0f;
	}

	internal bool ContainsHit(SKPoint point)
	{
		if (!_companionHitAvailable)
			return false;
		float dx = point.X - VisualBounds.MidX;
		float dy = point.Y - VisualBounds.MidY;
		float radius = VisualBounds.Width / 2f;
		return dx * dx + dy * dy <= radius * radius;
	}

	internal void SyncWhileHidden(FrameState state)
	{
		_slotPrimaryShown = state.PrimaryActivity;
		_slotCompanionShown = state.CompanionActivity;
		_previousSlotPrimary = IslandActivity.None;
		_previousSlotCompanion = IslandActivity.None;
		_agentKeylineColor = null;
		_slotMorphElapsed = SlotMorphDuration;
		_slotMorphWaiting = false;
		_activityRevision = state.ActivityRevision;
		ResetHit();
	}

	// Both slots show the same lead. Advance its tint only once, even during a swap.
	internal SKColor? UpdateAgentKeyline(in AgentsPanelState panel, bool separated)
	{
		if (PrimaryShown != IslandActivity.Agent && CompanionShown != IslandActivity.Agent)
		{
			bool departing = separated && CompanionShown == IslandActivity.None && PreviousCompanion == IslandActivity.Agent;
			if (_agentKeylineColor.HasValue && !departing && GetSlotMorphProgress() >= 0.999f)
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
			if (_activityRevision >= 0)
			{
				_previousSlotPrimary = _slotPrimaryShown;
				_previousSlotCompanion = _slotCompanionShown;
				_slotMorphWaiting = state.PrimaryActivity != _slotPrimaryShown ||
					(_slotCompanionShown != IslandActivity.None && state.CompanionActivity != IslandActivity.None);
				_slotMorphElapsed = SlotMorphDuration;
			}
			_slotPrimaryShown = state.PrimaryActivity;
			_slotCompanionShown = state.CompanionActivity;
			_activityRevision = revision;
		}
		if (ReduceMotion)
		{
			_slotMorphElapsed = SlotMorphDuration;
			_slotMorphWaiting = false;
		}
		else if (_slotMorphWaiting)
		{
			if (state.CompactOpacity <= 0.02f) return;
			_slotMorphElapsed = 0f;
			_slotMorphWaiting = false;
		}
		else if (_slotMorphElapsed < SlotMorphDuration)
		{
			_slotMorphElapsed += _frameDeltaSeconds * state.AnimationSpeed;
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

	internal void Draw(SKCanvas canvas, SKRect layout, IslandPathCache island, bool interactive, float islandPresence,
		IslandSurface surface, in PanelContent content, double nowSeconds,
		SKPoint? panelPointer, ArtworkTransition artworkTransition, float expansion)
	{
		IslandActivity previous = _previousSlotCompanion;
		// The departing icon travels with its shell. Only a swap replaces content in place.
		IslandActivity activity = _slotCompanionShown == IslandActivity.None ? previous : _slotCompanionShown;
		if (layout.IsEmpty || activity == IslandActivity.None || surface == IslandSurface.Clear)
			return;

		bool hovered = interactive && panelPointer is { } point && SKRect.Inflate(layout, 3f, 3f).Contains(point);
		bool pressed = hovered && PressedHit.Kind == IslandHit.Companion;
		float hover = GetHitAlpha(IslandHit.Companion, hovered);
		float press = GetHitScale(IslandHit.Companion, pressed);
		float bounce = Context.GetPressBounce(IslandHit.Companion);
		if (IsAnimationPending(hover, hovered ? 1f : 0f) || IsAnimationPending(press, pressed ? 1f : 0f) || bounce != 0f)
		{
			RequestAnimationFrameIfMotionEnabled("CompanionPress");
			RequestRedraw();
		}

		float size = layout.Width * (1f + 0.055f * hover - 0.09f * press + 0.05f * bounce);
		var visual = SKRect.Create(layout.MidX - size / 2f, layout.MidY - size / 2f, size, size);
		int saveCount = canvas.Save();
		try
		{
			if (!island.ClipOutsideIsland(canvas, visual)) return;
			VisualBounds = visual;
			VisualOpacity = islandPresence;
			_companionHitAvailable = interactive;

			// Local coordinates keep the path reusable while the circle moves and scales.
			float diameter = CompanionDiameter;
			float radius = diameter / 2f;
			SKRect bounds = SKRect.Create(0f, 0f, diameter, diameter);
			SKPath path = GetCompanionPath(bounds, radius);
			canvas.Translate(visual.Left, visual.Top);
			canvas.Scale(size / diameter);
			bool useGlass = Theme.Glass && surface == IslandSurface.Theme;
			ChromaFinish? chroma = surface == IslandSurface.Theme ? Theme.Chroma : null;
			if ((!useGlass || !Context.TryDrawUncachedGlassSurface(canvas, path, bounds, radius))
				&& (chroma is null || !Context.TryDrawUncachedChromaSurface(canvas, path, bounds, radius, chroma)))
			{
				_fillPaint.Color = surface == IslandSurface.Black ? DarkBackdrop : Theme.Pill;
				canvas.DrawPath(path, _fillPaint);
				if (useGlass)
					Context.DrawGlassHighlight(canvas, path, bounds);
			}

			float morph = GetSlotMorphProgress();
			bool swapping = previous != IslandActivity.None && previous != activity && morph < 0.999f;
			canvas.Save();
			canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			if (swapping)
			{
				bool vertical = Side is IslandSide.Left or IslandSide.Right;
				float offset = 3f * (1f - morph);
				canvas.Translate(vertical ? 0f : -offset, vertical ? -offset : 0f);
				DrawCompanionContent(canvas, bounds, previous, SlotOutWeight(morph), artworkTransition, content, nowSeconds);
				canvas.Translate(vertical ? 0f : 2f * offset, vertical ? 2f * offset : 0f);
			}
			DrawCompanionContent(canvas, bounds, activity, swapping ? SlotInWeight(morph) : 1f, artworkTransition, content, nowSeconds);
			canvas.Restore();

			var keyline = new IslandKeyline(Theme, useGlass, surface == IslandSurface.Theme && Theme.LightSurface,
				Context.GetGlassEdgeStrength(bounds), expansion, _agentKeylineColor);
			_edgePaint.Color = keyline.ResolveDisplayed(content, previous, activity, swapping, morph);
			_edgePaint.StrokeWidth = IslandKeyline.StrokeWidth;
			canvas.DrawCircle(radius, radius, radius - IslandKeyline.Inset, _edgePaint);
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

	private SKPath GetCompanionPath(SKRect bounds, float radius)
	{
		if (_companionPath?.Bounds == bounds) return _companionPath;
		using var path = new SKPathBuilder();
		path.AddRoundRect(bounds, radius, radius);
		_companionPath?.Dispose();
		return _companionPath = path.Detach();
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
		_presenceLayerPaint.Dispose();
		_edgePaint.Dispose();
	}
}
