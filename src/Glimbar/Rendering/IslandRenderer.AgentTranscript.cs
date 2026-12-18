using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawAgentTranscript(SKCanvas canvas, SKRect rect, SKRect headerRect, AgentSession session, AgentsPanelState state, float opacity)
	{
		AgentSummary? summary = state.Summary;
		float top = headerRect.Top;
		SKColor agentColor = GetAgentSessionColor(session);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronLeft, headerRect.Left + 6f, top + 13f, 16f, GetForegroundColor().WithAlpha((byte)(204f * opacity)));
		RegisterHit(IslandHit.AgentBack, SKRect.Create(headerRect.Left - 6f, top - 2f, 26f, 30f));
		SKRect avatar = SKRect.Create(headerRect.Left + 22f, top + 1f, 24f, 24f);
		DrawAgentAvatar(canvas, avatar, session, false, opacity, false);
		float right = headerRect.Right;
		string elapsed = FormatShortDuration(state.Now - session.Since);
		_textPaint.Color = GetMutedTextColor(140, opacity);
		DrawText(canvas, elapsed, right, top + 10f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		float metricsWidth = MeasureTextWidth(_monoCaptionFont, elapsed);
		if (summary is not null && summary.TodoTotal > 0)
		{
			metricsWidth = MathF.Max(metricsWidth, DrawStepProgress(canvas, right, top + 22f, summary.TodoDone, summary.TodoTotal, agentColor, opacity));
		}
		float textLeft = avatar.Right + 10f;
		string? title = summary?.Name;
		if (string.IsNullOrEmpty(title))
		{
			title = state.GetTitle(session);
		}
		if (string.IsNullOrEmpty(title))
		{
			title = session.Project.Length > 0 ? session.Project : GetAgentDisplayName(session);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(242f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, right - metricsWidth - 12f - textLeft), textLeft, top + 11f, SKTextAlign.Left, _bodyFont, _textPaint);
		var (statusIcon, statusLine, statusInk) = GetAgentStatusLine(session, false, agentColor, opacity);
		string projectSuffix = ((session.Project.Length > 0) ? ("  ·  " + session.Project) : "");
		IconPainter.DrawCenteredIcon(canvas, statusIcon, textLeft + 5f, top + 21.5f, 10.5f, statusInk);
		float statusWidth = right - metricsWidth - 12f - (textLeft + 15f);
		string visibleStatus = EllipsizeText(statusLine, _captionFont, statusWidth);
		_textPaint.Color = statusInk;
		DrawText(canvas, visibleStatus, textLeft + 15f, top + 25.5f, SKTextAlign.Left, _captionFont, _textPaint);
		float projectWidth = statusWidth - MeasureTextWidth(_captionFont, visibleStatus);
		if (projectSuffix.Length > 0 && projectWidth > 30f)
		{
			_textPaint.Color = GetMutedTextColor(115, opacity);
			DrawText(canvas, EllipsizeText(projectSuffix, _captionFont, projectWidth), textLeft + 15f + MeasureTextWidth(_captionFont, visibleStatus), top + 25.5f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		float bodyTop = top + 38f;
		float bodyBottom = rect.Bottom - 50f;
		IReadOnlyList<AgentStep> steps = summary?.Steps ?? Array.Empty<AgentStep>();
		float transcriptRight = ((steps.Count > 0) ? (headerRect.Left + MathF.Round(headerRect.Width * 0.6f)) : headerRect.Right);
		float cursorY = bodyTop;
		string? prompt = summary?.Prompt;
		if (prompt != null && prompt.Length > 0)
		{
			string author = GlimbarLocalization.Translate("You");
			SKRect promptBounds = SKRect.Create(headerRect.Left, cursorY, transcriptRight - headerRect.Left, 20f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(16f * opacity));
			DrawRoundRect(canvas, promptBounds, ScaleByPanelFactor(10f), _fillPaint);
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, author, promptBounds.Left + 9f, promptBounds.MidY + 4f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
			float promptLeft = promptBounds.Left + 9f + MeasureTextWidth(_monoCaptionFont, author) + 7f;
			_textPaint.Color = GetMutedTextColor(184, opacity);
			DrawText(canvas, EllipsizeText(prompt, _captionFont, promptBounds.Right - 9f - promptLeft), promptLeft, promptBounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			cursorY = promptBounds.Bottom + 7f;
		}
		string? reply = summary?.Reply;
		string message;
		if (!string.IsNullOrEmpty(reply))
		{
			message = reply;
		}
		else if (summary is null && session.Transcript.Length == 0)
		{
			message = GlimbarLocalization.Translate("Its messages are not saved, so there is nothing to show.");
		}
		else if (session.State is AgentState.Working or AgentState.Waiting)
		{
			message = GetAgentStatusText(session);
		}
		else
		{
			message = summary is null ? "" : GlimbarLocalization.Translate("Nothing said yet in this conversation.");
		}
		string activity = ((steps.Count == 0) ? FormatAgentActivity(summary?.Activity) : "");
		float replyBottom = bodyBottom - ((activity.Length > 0) ? 14f : 0f);
		IReadOnlyList<string> lines = WrapTextLines(message, _captionFont, transcriptRight - headerRect.Left - 2f, Math.Max(1, (int)((replyBottom - cursorY) / 15f)));
		_textPaint.Color = ((summary is not null && summary.Reply.Length > 0) ? GetForegroundColor().WithAlpha((byte)(230f * opacity)) : GetMutedTextColor(153, opacity));
		foreach (string line in lines)
		{
			cursorY += 12f;
			DrawText(canvas, line, headerRect.Left + 1f, cursorY, SKTextAlign.Left, _captionFont, _textPaint);
			cursorY += 3f;
		}
		if (activity.Length > 0)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, EllipsizeText(activity, _monoCaptionFont, headerRect.Width), headerRect.Left, bodyBottom, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		}
		if (steps.Count > 0)
		{
			DrawAgentSteps(canvas, new SKRect(transcriptRight + 14f, bodyTop, headerRect.Right, bodyBottom), steps, session.State == AgentState.Working, agentColor, opacity);
		}
		DrawAgentActionBar(canvas, rect, headerRect, session, state.CanType, state.HostApp, opacity);
	}

	private float DrawStepProgress(SKCanvas canvas, float x, float y, int completed, int total, SKColor color, float opacity)
	{
		string progressLabel = $"{completed}/{total}";
		_textPaint.Color = GetMutedTextColor(166, opacity);
		DrawText(canvas, progressLabel, x, y + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		SKRect track = SKRect.Create(x - MeasureTextWidth(_monoCaptionFont, progressLabel) - 6f - 30f, y - 1.5f, 30f, 3f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(28f * opacity));
		DrawRoundRect(canvas, track, 1.5f, _fillPaint);
		_fillPaint.Color = color.WithAlpha((byte)(255f * opacity));
		DrawRoundRect(canvas, new SKRect(track.Left, track.Top, track.Left + 30f * (float)completed / (float)Math.Max(1, total), track.Bottom), 1.5f, _fillPaint);
		return MeasureTextWidth(_monoCaptionFont, progressLabel) + 6f + 30f;
	}

	private void DrawAgentSteps(SKCanvas canvas, SKRect rect, IReadOnlyList<AgentStep> steps, bool isWorking, SKColor color, float opacity)
	{
		int rowCapacity = Math.Max(1, (int)((rect.Height + 2f) / 15f));
		List<AgentStep> visibleSteps = steps.Skip(Math.Max(0, steps.Count - rowCapacity)).ToList();
		float iconX = rect.Left + 6f;
		float firstY = rect.Top + 7.5f;
		float lastY = firstY + (float)(visibleSteps.Count - 1) * 15f;
		if (visibleSteps.Count > 1)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(24f * opacity));
			canvas.DrawRect(SKRect.Create(iconX - 0.5f, firstY, 1f, lastY - firstY), _fillPaint);
		}
		for (int index = 0; index < visibleSteps.Count; index++)
		{
			AgentStep step = visibleSteps[index];
			bool isLatest = index == visibleSteps.Count - 1;
			float centerY = firstY + (float)index * 15f;
			float stepOpacity = (isLatest ? 1f : (0.45f + 0.4f * (float)index / (float)Math.Max(1, visibleSteps.Count - 1)));
			_fillPaint.Color = BlendColor(Theme.Pill, GetContrastColor(), 0.05f).WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(iconX, centerY, 6.5f, _fillPaint);
			float pulse = (((isLatest & isWorking) && !ReduceMotion) ? (0.6f + 0.4f * (0.5f + 0.5f * MathF.Sin((float)_animationClock * 5f))) : 1f);
			SKColor iconColor = (isLatest ? AdaptAgentColorToTheme(color, 0.35f).WithAlpha((byte)(255f * opacity * pulse)) : GetForegroundColor().WithAlpha((byte)(176f * stepOpacity * opacity)));
			IconPainter.DrawCenteredIcon(canvas, GetAgentToolIcon(step.Kind), iconX, centerY, 10f, iconColor);
			_textPaint.Color = (isLatest ? GetForegroundColor().WithAlpha((byte)(240f * opacity)) : GetMutedTextColor((int)(byte)(192f * stepOpacity), opacity));
			string label = ((step.Target.Length > 0) ? step.Target : GetAgentToolLabel(step.Kind));
			DrawText(canvas, EllipsizeText(label, _captionFont, rect.Right - (iconX + 11f)), iconX + 11f, centerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		if (isWorking && !ReduceMotion)
		{
			RequestAnimationFrameIfMotionEnabled("DrawAgentSteps");
		}
	}

	private void DrawAgentActionBar(SKCanvas canvas, SKRect rect, SKRect footerRect, AgentSession session, bool? isExpanded, string hostApp, float opacity)
	{
		bool isWaiting = session.State == AgentState.Waiting;
		bool hasHostApp = hostApp.Length > 0;
		List<(GlimbarIcon Icon, string Label, IslandHit Hit, bool Primary)> actions = new();
		if (isExpanded != false)
		{
			if (!isWaiting)
			{
				actions.Add((GlimbarIcon.Reply, GlimbarLocalization.Translate("Reply"), IslandHit.AgentReply, true));
			}
			bool canStop = AgentCommandCatalog.IsSupportedAgent(session.Agent) &&
				session.State is AgentState.Working or AgentState.Waiting or AgentState.Unknown;
			if (canStop)
			{
				actions.Add((GlimbarIcon.Square, GlimbarLocalization.Translate("Stop"), IslandHit.AgentStop, false));
			}
			if (!isWaiting && AgentCommandCatalog.GetLaunchCommand(session.Agent) != null)
			{
				actions.Add((GlimbarIcon.SquarePen, GlimbarLocalization.Translate("New chat"), IslandHit.AgentNew, false));
			}
		}
		if (session.Pid.HasValue || session.Agent != AgentKind.Custom)
		{
			if (isExpanded == false)
			{
				actions.Add((GlimbarIcon.ExternalLink, hasHostApp ? GlimbarLocalization.TranslateFormat("Open {0}", hostApp) : GlimbarLocalization.Translate("Open its window"), IslandHit.AgentTerminal, true));
			}
			else
			{
				actions.Add((hasHostApp ? GlimbarIcon.ExternalLink : GlimbarIcon.Terminal, hasHostApp ? GlimbarLocalization.TranslateFormat("Open {0}", hostApp) : GlimbarLocalization.Translate("Terminal"), IslandHit.AgentTerminal, isWaiting));
			}
		}
		if (actions.Count == 0)
		{
			return;
		}
		float buttonGap = 8f;
		float leftPadding = 12f;
		float iconGap = 6f;
		float rightPadding = 12f;
		float ButtonWidth(float textWidth) => leftPadding + 14f + iconGap + rightPadding + textWidth;
		float ButtonsWidth(float[] widths) => widths.Sum() + buttonGap * (actions.Count - 1);
		float[] textWidths = actions.Select(action => MeasureTextWidth(_captionFont, action.Label)).ToArray();
		float[] buttonWidths = textWidths.Select(ButtonWidth).ToArray();
		if (ButtonsWidth(buttonWidths) > footerRect.Width)
		{
			buttonGap = 6f;
			leftPadding = 10f;
			iconGap = 4f;
			rightPadding = 10f;
			buttonWidths = textWidths.Select(ButtonWidth).ToArray();
		}
		string[] buttonLabels = actions.Select(action => action.Label).ToArray();
		float buttonsWidth = ButtonsWidth(buttonWidths);
		if (buttonsWidth > footerRect.Width)
		{
			float chrome = actions.Count * (leftPadding + 14f + iconGap + rightPadding) + buttonGap * (actions.Count - 1);
			float textSpace = MathF.Max(0f, footerRect.Width - chrome);
			float remainingText = textSpace;
			float textCap = 0f;
			float[] sortedWidths = textWidths.OrderBy(width => width).ToArray();
			for (int index = 0; index < sortedWidths.Length; index++)
			{
				float share = remainingText / (sortedWidths.Length - index);
				textCap = share;
				if (sortedWidths[index] > share)
				{
					break;
				}
				remainingText -= sortedWidths[index];
			}
			buttonLabels = actions.Select((action, index) =>
				textWidths[index] <= textCap ? action.Label : EllipsizeText(action.Label, _captionFont, textCap)).ToArray();
			buttonWidths = buttonLabels.Select(label => ButtonWidth(MeasureTextWidth(_captionFont, label))).ToArray();
			buttonsWidth = ButtonsWidth(buttonWidths);
		}
		string hint = (((isExpanded != false) & isWaiting)
			? (hasHostApp ? GlimbarLocalization.TranslateFormat("Answer it in {0}.", hostApp) : GlimbarLocalization.Translate("Answer it in its terminal."))
			: "");
		float hintWidth = 0f;
		if (hint.Length > 0)
		{
			float availableHint = footerRect.Width - buttonsWidth - 14f;
			if (availableHint > 0f)
			{
				hintWidth = MathF.Min(MeasureTextWidth(_captionFont, hint), availableHint);
			}
		}
		float barWidth = buttonsWidth + ((hintWidth > 0f) ? (hintWidth + 14f) : 0f);
		float left = footerRect.Left + MathF.Max(0f, (footerRect.Width - barWidth) / 2f);
		float top = rect.Bottom - 16f - 26f;
		if (hintWidth > 0f)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, EllipsizeText(hint, _captionFont, hintWidth), left, top + 13f + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			left += hintWidth + 14f;
		}
		float buttonOpacity = ((!isExpanded.HasValue) ? 0.5f : 1f);
		for (int index = 0; index < actions.Count; index++)
		{
			var (icon, label, hit, primary) = actions[index];
			SKRect button = SKRect.Create(left, top, buttonWidths[index], 26f);
			if (primary)
			{
				_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity * buttonOpacity));
				DrawRoundRect(canvas, button, ScaleByPanelFactor(13f), _fillPaint);
			}
			else
			{
				DrawRoundedOutline(canvas, button, 13f, opacity * buttonOpacity);
			}
			SKColor ink = (primary ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((float)(primary ? 255 : 230) * opacity * buttonOpacity));
			IconPainter.DrawCenteredIcon(canvas, icon, button.Left + leftPadding + 7f, button.MidY, 14f, ink);
			_textPaint.Color = ink;
			DrawText(canvas, buttonLabels[index], button.Left + leftPadding + 14f + iconGap, button.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			if (isExpanded.HasValue || hit == IslandHit.AgentTerminal)
			{
				RegisterHit(hit, button);
			}
			left += buttonWidths[index] + buttonGap;
		}
	}

	private static string FormatAgentActivity(AgentActivityMetrics? activity)
	{
		if (activity is null || activity.IsEmpty)
		{
			return "";
		}
		List<string> parts = new List<string>();
		int editedCount = activity.EditedFiles.Count;
		if (editedCount > 0)
		{
			parts.Add((editedCount <= 2) ? GlimbarLocalization.TranslateFormat("Edited {0}", string.Join(", ", activity.EditedFiles)) : GlimbarLocalization.TranslateFormat("Edited {0} files", editedCount));
		}
		if (activity.Commands > 0)
		{
			parts.Add((activity.Commands == 1) ? GlimbarLocalization.Translate("1 command") : GlimbarLocalization.TranslateFormat("{0} commands", activity.Commands));
		}
		if (activity.Reads > 0)
		{
			parts.Add((activity.Reads == 1) ? GlimbarLocalization.Translate("1 file read") : GlimbarLocalization.TranslateFormat("{0} files read", activity.Reads));
		}
		if (activity.Searches > 0)
		{
			parts.Add((activity.Searches == 1) ? GlimbarLocalization.Translate("1 search") : GlimbarLocalization.TranslateFormat("{0} searches", activity.Searches));
		}
		if (activity.WebLookups > 0)
		{
			parts.Add((activity.WebLookups == 1) ? GlimbarLocalization.Translate("1 web lookup") : GlimbarLocalization.TranslateFormat("{0} web lookups", activity.WebLookups));
		}
		return string.Join(" · ", parts);
	}
}
