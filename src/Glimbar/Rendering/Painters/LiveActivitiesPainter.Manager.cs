using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Agents.Activity;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class LiveActivitiesPainter
{
	internal void DrawManager(SKCanvas canvas, SKRect bounds, CardPanelController controller,
		in PanelContent content, MediaSnapshot media, double nowSeconds)
	{
		ActivitySlotCoordinator slots = controller.ActivitySlots;
		var (primary, companion) = slots.Project();
		bool canSwitch = slots.PreferredPrimary == IslandActivity.None;
		float opacity = controller.ExpandedOpacity;
		const float height = CardPanelSpringTargets.ActivityRowHeight;
		float right = bounds.Right - 16f;
		for (int i = 0; i < slots.Activities.Count; i++)
		{
			IslandActivity activity = slots.Activities[i];
			bool hidden = slots.IsDismissed(activity);
			bool pinned = slots.Pinned == activity;
			bool main = primary == activity;
			bool secondary = !controller.IsNotchShape && companion == activity;
			float y = bounds.Top + 28f + (i + 0.5f) * height;
			if (main)
			{
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(38f * opacity));
				DrawRoundRect(canvas, SKRect.Create(bounds.Left + 12f, y - 15f, bounds.Width - 24f, 30f), ScaleByPanelFactor(12f), _fillPaint);
			}
			string role = GlimbarLocalization.Translate(main ? "Main" : secondary ? "Companion" : hidden ? "Hidden" : "");
			float left = bounds.Left + 44f;
			float width = right - left - 165f;
			if (role.Length != 0)
			{
				_textPaint.Color = GetMutedTextColor(main ? 255 : 184, opacity);
				DrawText(canvas, role, right - 165f, y + 4f, SKTextAlign.Right, _captionFont, _textPaint);
				width -= MeasureTextWidth(_captionFont, role) + 8f;
			}
			var (icon, title, detail) = DescribeActivity(activity, content, media, nowSeconds);
			_textPaint.Color = GetMutedTextColor(hidden ? 155 : 255, opacity);
			IconPainter.DrawCenteredIcon(canvas, icon, left - 16f, y, 16f, _textPaint.Color);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate(title), _bodyFont, width), left,
				y + (detail.Length == 0 ? 5f : -1f), SKTextAlign.Left, _bodyFont, _textPaint);
			if (detail.Length != 0)
			{
				_textPaint.Color = GetMutedTextColor(165, opacity);
				DrawText(canvas, EllipsizeText(detail, _captionFont, width), left, y + 11f, SKTextAlign.Left, _captionFont, _textPaint);
			}

			if (!hidden)
			{
				if (!main && !canSwitch)
					DrawActivityAction(canvas, activity, IslandHit.ActivityPin, "Pin to main", right - 156f, y, 104f, opacity);
				else
				{
					if (!main) DrawActivityAction(canvas, activity, IslandHit.ActivitySwitch, "Switch", right - 156f, y, 52f, opacity);
					DrawActivityAction(canvas, activity, pinned ? IslandHit.ActivityUnpin : IslandHit.ActivityPin,
						pinned ? "Unpin" : "Pin", right - 100f, y, 48f, opacity);
				}
			}
			DrawActivityAction(canvas, activity, hidden ? IslandHit.ActivityRestore : IslandHit.ActivityHide,
				hidden ? "Show" : "Hide", right - 48f, y, 48f, opacity);
		}
	}

	private void DrawActivityAction(SKCanvas canvas, IslandActivity activity, IslandHit action, string label,
		float left, float y, float width, float opacity)
	{
		// An arrival can move a row between press and release. Hits follow the activity, not its index.
		int id = (int)activity;
		SKRect hit = SKRect.Create(left, y - 14f, width, 28f);
		SKPoint? pointer = GetPanelPointer();
		float hover = GetHitAlpha(action, IsPointInRect(pointer, hit), id);
		float press = GetHitScale(action, IsPressedHit(action, pointer, hit, id), id);
		bool pinned = action == IslandHit.ActivityUnpin;
		bool subtle = action is IslandHit.ActivityHide or IslandHit.ActivityPin;
		float fill = (pinned ? 64f : subtle ? 0f : 28f) + 35f * hover + 24f * press;
		if (fill > 0f)
		{
			_fillPaint.Color = (pinned ? _pinOrange : GetContrastColor()).WithAlpha((byte)(fill * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(hit, -press, -3f - press), ScaleByPanelFactor(11f), _fillPaint);
		}
		_textPaint.Color = GetMutedTextColor(subtle ? (int)(190f + 65f * hover) : 245, opacity);
		DrawText(canvas, GlimbarLocalization.Translate(label), hit.MidX, y + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(action, hit, id);
	}

	private static (GlimbarIcon Icon, string Title, string Detail) DescribeActivity(IslandActivity activity,
		in PanelContent content, MediaSnapshot media, double nowSeconds) => activity switch
	{
		IslandActivity.Media => (GlimbarIcon.Music, "Now playing", media.Title),
		IslandActivity.FocusTimer => (GlimbarIcon.Timer, "Focus timer", content.Timer.GetRemainingText(content.TimerNow)),
		IslandActivity.Call => (GlimbarIcon.Phone, "Calls", ActiveDurationTracker.FormatDuration(content.Call.Elapsed)),
		IslandActivity.Recording => (GlimbarIcon.Record, "Recording",
			ActiveDurationTracker.FormatDuration(TimeSpan.FromSeconds(Math.Max(0d, nowSeconds - content.Recording.SinceSeconds)))),
		IslandActivity.Download => (GlimbarIcon.Download, "Downloads", content.DownloadFraction is float progress
			? FormatPercent(progress) : content.Downloads.Count > 0 ? content.Downloads[0].Name : ""),
		IslandActivity.Export => (GlimbarIcon.Video, "Video export", content.Exports.Count > 0 ? content.Exports[0].Name : ""),
		IslandActivity.Agent => (GlimbarIcon.Terminal, "AI agents", content.Agents.Lead is { } lead ? AgentsPainter.GetAgentDisplayName(lead) : ""),
		_ => throw new ArgumentOutOfRangeException(nameof(activity))
	};
}
