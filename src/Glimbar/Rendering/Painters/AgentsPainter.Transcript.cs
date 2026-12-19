using System;
using System.Collections.Generic;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class AgentsPainter
{
	private readonly record struct AgentAction(GlimbarIcon Icon, string Label, IslandHit Hit, bool Primary, bool TrackHit);
	internal readonly record struct ActionBarKey(
		AgentKind Agent, string SessionKey, AgentState State, int? Pid, bool? IsExpanded, string HostApp,
		float FooterWidth, SKFont CaptionFont, string Language);
	private sealed class ActionBarLayout(
		AgentAction[] actions, string[] labels, float[] buttonWidths, string hint, float hintWidth,
		float buttonGap, float leftPadding, float iconGap, float buttonOpacity, float barWidth)
	{
		internal AgentAction[] Actions { get; } = actions;
		internal string[] Labels { get; } = labels;
		internal float[] ButtonWidths { get; } = buttonWidths;
		internal string Hint { get; } = hint;
		internal float HintWidth { get; } = hintWidth;
		internal float ButtonGap { get; } = buttonGap;
		internal float LeftPadding { get; } = leftPadding;
		internal float IconGap { get; } = iconGap;
		internal float ButtonOpacity { get; } = buttonOpacity;
		internal float BarWidth { get; } = barWidth;
	}

	private ActionBarLayout? _actionBarLayout;
	private ActionBarKey _actionBarKey;
	private bool _actionBarKeyValid;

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
			metricsWidth = MathF.Max(metricsWidth, DrawStepProgress(canvas, right, top + 22f, summary.TodoDone, summary.TodoTotal, agentColor, opacity));
		float textLeft = avatar.Right + 10f;
		string? title = summary?.Name;
		if (string.IsNullOrEmpty(title))
			title = state.GetTitle(session);
		if (string.IsNullOrEmpty(title))
			title = session.Project.Length > 0 ? session.Project : GetAgentDisplayName(session);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(242f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, right - metricsWidth - 12f - textLeft), textLeft, top + 11f, SKTextAlign.Left, _bodyFont, _textPaint);
		var (statusIcon, statusLine, statusInk) = GetAgentStatusLine(session, false, agentColor, opacity);
		string projectSuffix = session.Project.Length > 0 ? "  ·  " + session.Project : "";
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
		float transcriptRight = steps.Count > 0 ? headerRect.Left + MathF.Round(headerRect.Width * 0.6f) : headerRect.Right;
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
			message = reply;
		else if (summary is null && session.Transcript.Length == 0)
			message = GlimbarLocalization.Translate("Its messages are not saved, so there is nothing to show.");
		else if (session.State is AgentState.Working or AgentState.Waiting)
			message = GetAgentStatusText(session);
		else
			message = summary is null ? "" : GlimbarLocalization.Translate("Nothing said yet in this conversation.");
		string activity = steps.Count == 0 ? FormatAgentActivity(summary?.Activity) : "";
		float replyBottom = bodyBottom - (activity.Length > 0 ? 14f : 0f);
		IReadOnlyList<string> lines = WrapTextLines(message, _captionFont, transcriptRight - headerRect.Left - 2f, Math.Max(1, (int)((replyBottom - cursorY) / 15f)));
		_textPaint.Color = summary is not null && summary.Reply.Length > 0
			? GetForegroundColor().WithAlpha((byte)(230f * opacity))
			: GetMutedTextColor(153, opacity);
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
			DrawAgentSteps(canvas, new SKRect(transcriptRight + 14f, bodyTop, headerRect.Right, bodyBottom), steps, session.State == AgentState.Working, agentColor, opacity);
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
		int visibleCount = Math.Min(rowCapacity, steps.Count);
		int firstVisible = steps.Count - visibleCount;
		float iconX = rect.Left + 6f;
		float firstY = rect.Top + 7.5f;
		float lastY = firstY + (float)(visibleCount - 1) * 15f;
		if (visibleCount > 1)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(24f * opacity));
			canvas.DrawRect(SKRect.Create(iconX - 0.5f, firstY, 1f, lastY - firstY), _fillPaint);
		}
		for (int index = 0; index < visibleCount; index++)
		{
			AgentStep step = steps[firstVisible + index];
			bool isLatest = index == visibleCount - 1;
			float centerY = firstY + (float)index * 15f;
			float stepOpacity = isLatest ? 1f : 0.45f + 0.4f * (float)index / (float)Math.Max(1, visibleCount - 1);
			_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.05f).WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(iconX, centerY, 6.5f, _fillPaint);
			float pulse = (isLatest & isWorking) && !ReduceMotion
				? 0.6f + 0.4f * (0.5f + 0.5f * MathF.Sin((float)_animationClock * 5f))
				: 1f;
			SKColor iconColor = isLatest
				? AdaptAgentColorToTheme(color, 0.35f).WithAlpha((byte)(255f * opacity * pulse))
				: GetForegroundColor().WithAlpha((byte)(176f * stepOpacity * opacity));
			IconPainter.DrawCenteredIcon(canvas, GetAgentToolIcon(step.Kind), iconX, centerY, 10f, iconColor);
			_textPaint.Color = isLatest
				? GetForegroundColor().WithAlpha((byte)(240f * opacity))
				: GetMutedTextColor((int)(byte)(192f * stepOpacity), opacity);
			string label = step.Target.Length > 0 ? step.Target : GetAgentToolLabel(step.Kind);
			DrawText(canvas, EllipsizeText(label, _captionFont, rect.Right - (iconX + 11f)), iconX + 11f, centerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		if (isWorking && !ReduceMotion)
			RequestAnimationFrameIfMotionEnabled("DrawAgentSteps");
	}

	private void DrawAgentActionBar(SKCanvas canvas, SKRect rect, SKRect footerRect, AgentSession session, bool? isExpanded, string hostApp, float opacity)
	{
		ActionBarLayout layout = GetActionBarLayout(session, isExpanded, hostApp, footerRect.Width);
		if (layout.Actions.Length == 0)
			return;
		float left = footerRect.Left + MathF.Max(0f, (footerRect.Width - layout.BarWidth) / 2f);
		float top = rect.Bottom - 16f - 26f;
		if (layout.HintWidth > 0f)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, layout.Hint, left, top + 13f + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			left += layout.HintWidth + 14f;
		}
		for (int index = 0; index < layout.Actions.Length; index++)
		{
			AgentAction action = layout.Actions[index];
			SKRect button = SKRect.Create(left, top, layout.ButtonWidths[index], 26f);
			if (action.Primary)
			{
				_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity * layout.ButtonOpacity));
				DrawRoundRect(canvas, button, ScaleByPanelFactor(13f), _fillPaint);
			}
			else
			{
				DrawRoundedOutline(canvas, button, 13f, opacity * layout.ButtonOpacity);
			}
			SKColor ink = (action.Primary ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)((float)(action.Primary ? 255 : 230) * opacity * layout.ButtonOpacity));
			IconPainter.DrawCenteredIcon(canvas, action.Icon, button.Left + layout.LeftPadding + 7f, button.MidY, 14f, ink);
			_textPaint.Color = ink;
			DrawText(canvas, layout.Labels[index], button.Left + layout.LeftPadding + 14f + layout.IconGap, button.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			if (action.TrackHit)
				RegisterHit(action.Hit, button);
			left += layout.ButtonWidths[index] + layout.ButtonGap;
		}
	}

	private ActionBarLayout GetActionBarLayout(AgentSession session, bool? isExpanded, string hostApp, float footerWidth)
	{
		ActionBarKey key = new(session.Agent, session.Key, session.State, session.Pid, isExpanded, hostApp,
			footerWidth, _captionFont, GlimbarLocalization.CurrentLanguage.Code);
		if (_actionBarLayout is not null && _actionBarKeyValid && _actionBarKey == key)
			return _actionBarLayout;
		ActionBarLayout layout = BuildActionBarLayout(session, isExpanded, hostApp, footerWidth);
		_actionBarLayout = layout;
		_actionBarKey = key;
		_actionBarKeyValid = true;
		return layout;
	}

	private ActionBarLayout BuildActionBarLayout(AgentSession session, bool? isExpanded, string hostApp, float footerWidth)
	{
		bool isWaiting = session.State == AgentState.Waiting;
		bool hasHostApp = hostApp.Length > 0;
		List<AgentAction> actions = [];
		if (isExpanded != false)
		{
			if (!isWaiting)
				actions.Add(new(GlimbarIcon.Reply, GlimbarLocalization.Translate("Reply"), IslandHit.AgentReply, true, false));
			bool canStop = AgentCommandCatalog.IsSupportedAgent(session.Agent) &&
				session.State is AgentState.Working or AgentState.Waiting or AgentState.Unknown;
			if (canStop)
				actions.Add(new(GlimbarIcon.Square, GlimbarLocalization.Translate("Stop"), IslandHit.AgentStop, false, false));
			if (!isWaiting && AgentCommandCatalog.GetLaunchCommand(session.Agent) != null)
				actions.Add(new(GlimbarIcon.SquarePen, GlimbarLocalization.Translate("New chat"), IslandHit.AgentNew, false, false));
		}
		if (session.Pid.HasValue || session.Agent != AgentKind.Custom)
		{
			if (isExpanded == false)
				actions.Add(new(GlimbarIcon.ExternalLink, hasHostApp ? GlimbarLocalization.TranslateFormat("Open {0}", hostApp) : GlimbarLocalization.Translate("Open its window"), IslandHit.AgentTerminal, true, false));
			else
				actions.Add(new(hasHostApp ? GlimbarIcon.ExternalLink : GlimbarIcon.Terminal, hasHostApp ? GlimbarLocalization.TranslateFormat("Open {0}", hostApp) : GlimbarLocalization.Translate("Terminal"), IslandHit.AgentTerminal, isWaiting, false));
		}
		int actionCount = actions.Count;
		if (actionCount == 0)
			return new ActionBarLayout([], [], [], "", 0f, 8f, 12f, 6f, 1f, 0f);

		float buttonGap = 8f;
		float leftPadding = 12f;
		float iconGap = 6f;
		float rightPadding = 12f;
		float[] textWidths = new float[actionCount];
		float[] buttonWidths = new float[actionCount];
		for (int index = 0; index < actionCount; index++)
			textWidths[index] = MeasureTextWidth(_captionFont, actions[index].Label);
		for (int index = 0; index < actionCount; index++)
			buttonWidths[index] = ActionButtonWidth(textWidths[index], leftPadding, iconGap, rightPadding);
		float buttonsWidth = ActionButtonsWidth(buttonWidths, buttonGap);
		if (buttonsWidth > footerWidth)
		{
			buttonGap = 6f;
			leftPadding = 10f;
			iconGap = 4f;
			rightPadding = 10f;
			for (int index = 0; index < actionCount; index++)
				buttonWidths[index] = ActionButtonWidth(textWidths[index], leftPadding, iconGap, rightPadding);
			buttonsWidth = ActionButtonsWidth(buttonWidths, buttonGap);
		}
		string[] buttonLabels = new string[actionCount];
		for (int index = 0; index < actionCount; index++)
			buttonLabels[index] = actions[index].Label;
		if (buttonsWidth > footerWidth)
		{
			float chrome = actionCount * (leftPadding + 14f + iconGap + rightPadding) + buttonGap * (actionCount - 1);
			float textSpace = MathF.Max(0f, footerWidth - chrome);
			float remainingText = textSpace;
			float textCap = 0f;
			float[] sortedWidths = new float[actionCount];
			Array.Copy(textWidths, sortedWidths, actionCount);
			Array.Sort(sortedWidths);
			for (int index = 0; index < sortedWidths.Length; index++)
			{
				float share = remainingText / (sortedWidths.Length - index);
				textCap = share;
				if (sortedWidths[index] > share)
					break;
				remainingText -= sortedWidths[index];
			}
			for (int index = 0; index < actionCount; index++)
			{
				if (textWidths[index] > textCap)
					buttonLabels[index] = EllipsizeText(actions[index].Label, _captionFont, textCap);
				buttonWidths[index] = ActionButtonWidth(MeasureTextWidth(_captionFont, buttonLabels[index]), leftPadding, iconGap, rightPadding);
			}
			buttonsWidth = ActionButtonsWidth(buttonWidths, buttonGap);
		}
		string hint = (isExpanded != false) & isWaiting
			? (hasHostApp ? GlimbarLocalization.TranslateFormat("Answer it in {0}.", hostApp) : GlimbarLocalization.Translate("Answer it in its terminal."))
			: "";
		float hintWidth = 0f;
		string hintLabel = "";
		if (hint.Length > 0)
		{
			float availableHint = footerWidth - buttonsWidth - 14f;
			if (availableHint > 0f)
			{
				hintWidth = MathF.Min(MeasureTextWidth(_captionFont, hint), availableHint);
				hintLabel = EllipsizeText(hint, _captionFont, hintWidth);
			}
		}
		float barWidth = buttonsWidth + (hintWidth > 0f ? hintWidth + 14f : 0f);
		AgentAction[] actionArray = new AgentAction[actionCount];
		for (int index = 0; index < actionCount; index++)
		{
			AgentAction action = actions[index];
			actionArray[index] = action with { TrackHit = isExpanded.HasValue || action.Hit == IslandHit.AgentTerminal };
		}
		float buttonOpacity = !isExpanded.HasValue ? 0.5f : 1f;
		return new ActionBarLayout(actionArray, buttonLabels, buttonWidths, hintLabel, hintWidth,
			buttonGap, leftPadding, iconGap, buttonOpacity, barWidth);
	}

	private static float ActionButtonWidth(float textWidth, float leftPadding, float iconGap, float rightPadding) =>
		leftPadding + 14f + iconGap + rightPadding + textWidth;

	private static float ActionButtonsWidth(float[] widths, float gap)
	{
		float total = 0f;
		for (int index = 0; index < widths.Length; index++)
			total += widths[index];
		return total + gap * (widths.Length - 1);
	}

	private static string FormatAgentActivity(AgentActivityMetrics? activity)
	{
		if (activity is null || activity.IsEmpty)
			return "";
		List<string> parts = [];
		int editedCount = activity.EditedFiles.Count;
		if (editedCount > 0)
			parts.Add(editedCount <= 2
				? GlimbarLocalization.TranslateFormat("Edited {0}", string.Join(", ", activity.EditedFiles))
				: GlimbarLocalization.TranslateFormat("Edited {0} files", editedCount));
		if (activity.Commands > 0)
			parts.Add(activity.Commands == 1 ? GlimbarLocalization.Translate("1 command") : GlimbarLocalization.TranslateFormat("{0} commands", activity.Commands));
		if (activity.Reads > 0)
			parts.Add(activity.Reads == 1 ? GlimbarLocalization.Translate("1 file read") : GlimbarLocalization.TranslateFormat("{0} files read", activity.Reads));
		if (activity.Searches > 0)
			parts.Add(activity.Searches == 1 ? GlimbarLocalization.Translate("1 search") : GlimbarLocalization.TranslateFormat("{0} searches", activity.Searches));
		if (activity.WebLookups > 0)
			parts.Add(activity.WebLookups == 1 ? GlimbarLocalization.Translate("1 web lookup") : GlimbarLocalization.TranslateFormat("{0} web lookups", activity.WebLookups));
		return string.Join(" · ", parts);
	}
}
