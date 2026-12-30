using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class AgentsPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private static readonly SKColor _claudeOrange = new(217, 119, 87);
	private static readonly SKColor _codexWhite = new(255, 255, 255);
	private static readonly SKColor _customAgentPurple = new(191, 90, 242);
	private static readonly SKColor _antigravityBlue = new(49, 134, 255);
	private static readonly SKColor _ohMyPiMagenta = new(248, 79, 204);
	private static readonly SKColor _piCoral = new(228, 138, 122);
	private static readonly SKColor _kikiVermilion = new(200, 64, 26);
	private static readonly SKColor _deepSeekIndigo = new(77, 107, 254);
	private static readonly SKColor _openCodeMono = new(241, 236, 236);
	private static readonly SKColor _zCodeWhite = new(255, 255, 255);
	private static readonly SKColor _geminiBlue = new(71, 150, 228);
	private static readonly SKColor _copilotGreen = new(15, 191, 62);
	private static readonly SKColor _qwenBlue = new(8, 45, 255);
	private static readonly SKColor _kimiCodeBlue = new(10, 122, 255);
	private static readonly SKColor[] _customAgentPalette =
	[
		new(90, 200, 250),
		new(byte.MaxValue, 159, 10),
		new(48, 209, 88),
		new(byte.MaxValue, 55, 95),
		new(byte.MaxValue, 214, 10),
		new(100, 210, byte.MaxValue)
	];
	private readonly SKColor[] _agentHighlightColors = new SKColor[3];
	private SKShader? _agentHighlightShader;
	private SKColor _agentHighlightKey;

	internal int AgentCount { get; private set; }
	internal int VisibleAgentRows { get; private set; } = 3;

	internal static string GetAgentKindName(AgentKind kind) => kind switch
	{
		AgentKind.Claude => "Claude Code",
		AgentKind.Codex => "Codex",
		AgentKind.Antigravity => "Antigravity",
		AgentKind.OhMyPi => "Oh My Pi",
		AgentKind.Pi => "Pi",
		AgentKind.Kiki => "Kiki",
		AgentKind.Gemini => "Gemini CLI",
		AgentKind.Copilot => "GitHub Copilot CLI",
		AgentKind.QwenCode => "Qwen Code",
		AgentKind.KimiCode => "Kimi Code",
		AgentKind.DeepSeekHarness => "DeepSeek Harness",
		AgentKind.OpenCode => "OpenCode",
		AgentKind.ZCode => "ZCode",
		AgentKind.Custom => GlimbarLocalization.Translate("Custom agent"),
		_ => "Unknown",
	};

	internal static string GetAgentDisplayName(AgentSession session) =>
		session.Label.Length <= 0 ? GetAgentKindName(session.Agent) : session.Label;

	private static string GetAgentStatusText(AgentSession session) => session.State switch
	{
		AgentState.Working => session.Detail switch
		{
			"" or "Working" => GlimbarLocalization.Translate("Working"),
			"Running a command" => GlimbarLocalization.Translate("Running a command"),
			"Searching the code" => GlimbarLocalization.Translate("Searching the code"),
			"Planning" => GlimbarLocalization.Translate("Planning"),
			_ => session.Detail
		},
		AgentState.Waiting => session.Detail.Length > 0 ? session.Detail : GlimbarLocalization.Translate("Needs you"),
		AgentState.Done => GlimbarLocalization.Translate("Done"),
		AgentState.Error => session.Detail.Length > 0 ? session.Detail : GlimbarLocalization.Translate("Stopped with an error"),
		AgentState.Unknown => GlimbarLocalization.Translate("No word for a while"),
		_ => GlimbarLocalization.Translate("Ready"),
	};

	internal SKColor GetAgentStateColor(AgentState state, float opacity) => state switch
	{
		AgentState.Working => IslandPaintColors.WorkingCyan.WithAlpha((byte)(255f * opacity)),
		AgentState.Waiting => IslandPaintColors.WaitingAmber.WithAlpha((byte)(255f * opacity)),
		AgentState.Error => _dangerRed.WithAlpha((byte)(255f * opacity)),
		AgentState.Done => _successGreen.WithAlpha((byte)(255f * opacity)),
		_ => GetForegroundColor().WithAlpha((byte)(102f * opacity)),
	};

	private const float PillTitleLimit = 110f, PillTitleGap = 7f, PillAvatarGap = 8f, PillStatusMinimum = 25f;
	private const float PillRightInset = 14f, PillTimeGap = 8f, PillDotStep = 9f, PillDotGap = 4f;
	private const int PillDotLimit = 4;
	private long _pillTimeBucket = -1;
	private string _pillTime = "";

	internal string PillTime(TimeSpan elapsed)
	{
		long seconds = Math.Max(0, elapsed.Ticks / TimeSpan.TicksPerSecond);
		long bucket = seconds < 60 ? seconds : seconds / 60 * 60;
		if (bucket != _pillTimeBucket)
		{
			_pillTime = FormatShortDuration(elapsed);
			_pillTimeBucket = bucket;
		}
		return _pillTime;
	}

	private static string PillTitle(AgentSession lead) =>
		lead.Project.Length == 0 || lead is { Agent: AgentKind.Codex, Project: "PROJECTLESS_CODEX_TASKS" }
			? GetAgentDisplayName(lead) : lead.Project;

	private static bool ShowsPillDot(AgentSession session, AgentSession lead) => !ReferenceEquals(session, lead) &&
		session.State is AgentState.Working or AgentState.Waiting or AgentState.Error;

	internal static float MeasurePillWidth(IIslandPaintContext context, AgentSessionCollection board, DateTimeOffset now)
	{
		IslandMetrics metrics = context.Metrics;
		if (board.Lead is not { } lead) return metrics.AgentPillWidth;
		int others = 0;
		for (int i = 0; i < board.Sessions.Count; i++)
			if (ShowsPillDot(board.Sessions[i], lead)) others++;
		float dots = others == 0 ? 0 : PillDotGap + Math.Min(others, PillDotLimit) * PillDotStep;
		if (others > PillDotLimit)
			dots += context.MeasureTextWidth(context.MonoCaptionFont, "+" + (others - PillDotLimit)) + PillDotGap;
		// Reserve both digits so crossing 9s or 59s doesn't resize the island.
		string clock = (now - lead.Since).TotalHours switch { < 1 => "00s", < 10 => "0h 00m", _ => "00h 00m" };
		string title = context.EllipsizeText(PillTitle(lead), context.CaptionFont, PillTitleLimit);
		string status = context.EllipsizeText(GetAgentStatusText(lead), context.CaptionFont, metrics.AgentPillWidth);
		float width = metrics.AgentPillArtInset + metrics.AgentPillArtSize + PillAvatarGap
			+ context.MeasureTextWidth(context.CaptionFont, title) + PillTitleGap
			+ MathF.Max(PillStatusMinimum, context.MeasureTextWidth(context.CaptionFont, status)) + dots
			+ PillTimeGap + context.MeasureTextWidth(context.MonoCaptionFont, clock) + PillRightInset;
		return MathF.Min(metrics.AgentPillWidth, MathF.Max(metrics.IdleWidth, MathF.Ceiling(width)));
	}

	internal void DrawAgentPill(SKCanvas canvas, SKRect rect, float opacity, PanelContent content, double nowSeconds)
	{
		AgentsPanelState panel = content.Agents;
		AgentSession? lead = panel.Lead;
		if (lead is null)
			return;
		float midY = rect.MidY;
		float avatarSize = _metrics.AgentPillArtSize;
		SKRect avatar = SKRect.Create(rect.Left + _metrics.AgentPillArtInset, midY - avatarSize / 2f, avatarSize, avatarSize);
		DrawAgentAvatar(canvas, avatar, lead, false, opacity, false);
		float contentRight = rect.Right - PillRightInset;
		string elapsed = PillTime(panel.Now - lead.Since);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, elapsed, contentRight, midY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		contentRight -= MeasureTextWidth(_monoCaptionFont, elapsed) + PillTimeGap;
		int otherActiveCount = 0;
		var ordered = panel.Ordered;
		for (int i = 0; i < ordered.Count; i++)
		{
			AgentSession session = ordered[i];
			if (ShowsPillDot(session, lead) && ++otherActiveCount <= PillDotLimit)
			{
				_fillPaint.Color = GetAgentStateColor(session.State, opacity);
				canvas.DrawCircle(contentRight - 3f, midY, 3f, _fillPaint);
				contentRight -= PillDotStep;
			}
		}
		if (otherActiveCount > PillDotLimit)
		{
			string overflowLabel = "+" + (otherActiveCount - PillDotLimit);
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, overflowLabel, contentRight, midY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			contentRight -= MeasureTextWidth(_monoCaptionFont, overflowLabel) + PillDotGap;
		}
		if (otherActiveCount > 0)
			contentRight -= PillDotGap;
		float textLeft = avatar.Right + PillAvatarGap;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string visibleTitle = EllipsizeText(PillTitle(lead), _captionFont, MathF.Min(PillTitleLimit, contentRight - textLeft));
		DrawText(canvas, visibleTitle, textLeft, midY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		textLeft += MeasureTextWidth(_captionFont, visibleTitle) + PillTitleGap;
		if (contentRight - textLeft >= PillStatusMinimum)
		{
			_textPaint.Color = lead.State == AgentState.Waiting
				? AdaptAgentColorToTheme(IslandPaintColors.WaitingAmber, 0f).WithAlpha((byte)(255f * opacity))
				: GetMutedTextColor(166, opacity);
			DrawText(canvas, EllipsizeText(GetAgentStatusText(lead), _captionFont, contentRight - textLeft), textLeft, midY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		RegisterHit(IslandHit.AgentPill, rect);
	}

	internal void DrawAgentsPanel(SKCanvas canvas, SKRect rect, float opacity, PanelContent content)
	{
		SKRect body = new SKRect(rect.Left + 16f, rect.Top + 28f, rect.Right - 16f, rect.Bottom - 12f);
		AgentsPanelState panel = content.Agents;
		AgentCount = 0;
		AgentSession? openSession = panel.Open;
		if (openSession is not null)
		{
			DrawAgentTranscript(canvas, rect, body, openSession, panel, opacity);
			return;
		}
		IReadOnlyList<AgentSession> sessions = panel.Ordered;
		AgentCount = sessions.Count;
		if (sessions.Count == 0)
		{
			DrawAgentsEmptyState(canvas, body, panel.Connected, opacity);
			return;
		}
		SKPoint? pointer = GetPanelPointer();
		float headerY = body.Top + 8f;
		float summaryRight = DrawAgentSummaryLine(canvas, body.Left, headerY, sessions, panel, opacity);
		float headerRight = body.Right;
		if (sessions.Any(candidate => candidate.State is AgentState.Listening or AgentState.Done or AgentState.Error))
			headerRight = DrawAgentHeaderAction(canvas, body.Right, headerY, GlimbarLocalization.Translate("Clear"), IslandHit.AgentsClear, opacity, pointer);
		float rowsTop = body.Top + 22f;
		int rowCapacity = Math.Max(1, (int)((body.Bottom - rowsTop + 5f) / 47f));
		VisibleAgentRows = rowCapacity;
		int firstIndex = Math.Clamp(panel.Scroll, 0, Math.Max(0, sessions.Count - rowCapacity));
		int visibleCount = Math.Min(rowCapacity, sessions.Count - firstIndex);
		string rangeLabel = GlimbarLocalization.TranslateFormat("{0}–{1} of {2}", firstIndex + 1, firstIndex + visibleCount, sessions.Count);
		if (sessions.Count > rowCapacity && summaryRight + 8f + MeasureTextWidth(_captionFont, rangeLabel) < headerRight - 6f)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, rangeLabel, summaryRight + 8f, headerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		for (int row = 0; row < visibleCount; row++)
		{
			AgentSession session = sessions[firstIndex + row];
			bool showCompletion = session.State == AgentState.Done || session.State == AgentState.Listening && panel.IsUnseen(session);
			DrawAgentListRow(canvas, SKRect.Create(body.Left, rowsTop + (float)row * 47f, body.Width, 42f), session,
				panel.GetTitle(session), showCompletion, firstIndex + row, opacity, panel.Now);
		}
	}

	private void DrawAgentsEmptyState(SKCanvas canvas, SKRect bounds, bool connected, float opacity)
	{
		float iconsY = bounds.MidY - 18f;
		AgentKind[] kinds =
		[
			AgentKind.Claude, AgentKind.Codex, AgentKind.Antigravity, AgentKind.Gemini,
			AgentKind.Copilot, AgentKind.OhMyPi, AgentKind.Pi, AgentKind.Kiki,
			AgentKind.KimiCode, AgentKind.QwenCode, AgentKind.DeepSeekHarness,
			AgentKind.OpenCode, AgentKind.ZCode
		];
		float spacing = MathF.Min(36f, MathF.Max(28f, (bounds.Width - 28f) / Math.Max(1, kinds.Length - 1)));
		float left = bounds.MidX - (kinds.Length - 1) * spacing * 0.5f - 14f;
		for (int index = 0; index < kinds.Length; index++)
		{
			SKRect iconBounds = SKRect.Create(left + (float)index * spacing, iconsY - 14f, 28f, 28f);
			SKColor agentColor = ResolveAgentColorForTheme(GetAgentKindColor(kinds[index]));
			_fillPaint.Color = agentColor.WithAlpha((byte)(36f * opacity));
			DrawRoundRect(canvas, iconBounds, ScaleByPanelFactor(8.5f), _fillPaint);
			DrawAgentGlyph(canvas, kinds[index], iconBounds.MidX, iconBounds.MidY, agentColor.WithAlpha(176), opacity, 1f, "");
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, GlimbarLocalization.Translate("No agents running"), bounds.MidX, iconsY + 36f, SKTextAlign.Center, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string hint = connected
			? GlimbarLocalization.Translate("Start a connected agent and it shows up here.")
			: GlimbarLocalization.Translate("Open Settings > AI agents.");
		DrawText(canvas, EllipsizeText(hint, _captionFont, bounds.Width), bounds.MidX, iconsY + 53f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private float DrawAgentSummaryLine(SKCanvas canvas, float x, float y, IReadOnlyList<AgentSession> sessions, AgentsPanelState state, float opacity)
	{
		var (working, waiting, done, errors) = AgentStateSummary.CountStates(sessions);
		done += sessions.Count(session => session.State == AgentState.Listening && state.IsUnseen(session));
		List<(string Label, SKColor Tint)> badges = [];
		if (waiting > 0)
			badges.Add((GlimbarLocalization.TranslateFormat("{0} needs you", waiting), IslandPaintColors.WaitingAmber));
		if (errors > 0)
			badges.Add((errors == 1 ? GlimbarLocalization.Translate("1 error") : GlimbarLocalization.TranslateFormat("{0} errors", errors), _dangerRed));
		if (working > 0)
			badges.Add((GlimbarLocalization.TranslateFormat("{0} working", working), IslandPaintColors.WorkingCyan));
		if (done > 0)
			badges.Add((GlimbarLocalization.TranslateFormat("{0} done", done), _successGreen));
		if (badges.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			string quietLabel = sessions.Count == 1
				? GlimbarLocalization.Translate("1 session, all quiet")
				: GlimbarLocalization.TranslateFormat("{0} sessions, all quiet", sessions.Count);
			DrawText(canvas, quietLabel, x + 2f, y + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			return x + 2f + MeasureTextWidth(_captionFont, quietLabel);
		}
		float badgeLeft = x;
		foreach (var (label, tint) in badges)
		{
			float badgeWidth = MeasureTextWidth(_captionFont, label) + 24f;
			SKRect badgeBounds = SKRect.Create(badgeLeft, y - 9f, badgeWidth, 18f);
			_fillPaint.Color = tint.WithAlpha((byte)(36f * opacity));
			DrawRoundRect(canvas, badgeBounds, ScaleByPanelFactor(9f), _fillPaint);
			_fillPaint.Color = tint.WithAlpha((byte)(255f * opacity));
			canvas.DrawCircle(badgeBounds.Left + 9f, y, 3f, _fillPaint);
			_textPaint.Color = AdaptAgentColorToTheme(tint, 0.35f).WithAlpha((byte)(255f * opacity));
			DrawText(canvas, label, badgeBounds.Left + 16f, y + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			badgeLeft = badgeBounds.Right + 5f;
		}
		return badgeLeft - 5f;
	}

	private SKColor AdaptAgentColorToTheme(SKColor color, float whiteBlend)
	{
		if (!Theme.LightSurface)
			return whiteBlend > 0f ? IslandPaintColors.Blend(color, SKColors.White, whiteBlend) : color;
		return IslandPaintColors.Blend(color, SKColors.Black, 0.45f);
	}

	private float DrawAgentHeaderAction(SKCanvas canvas, float right, float centerY, string label, IslandHit hit, float opacity, SKPoint? pointer)
	{
		float buttonWidth = MeasureTextWidth(_captionFont, label) + 16f;
		SKRect button = SKRect.Create(right - buttonWidth, centerY - 10f, buttonWidth, 20f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, button));
		DrawHoverHighlight(canvas, button, 8f, hover * 0.6f, opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)((144f + 111f * hover) * opacity));
		DrawText(canvas, label, button.MidX, centerY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(hit, button);
		return button.Left;
	}

	internal static SKColor GetAgentKindColor(AgentKind kind) => kind switch
	{
		AgentKind.Claude => _claudeOrange,
		AgentKind.Codex => _codexWhite,
		AgentKind.Antigravity => _antigravityBlue,
		AgentKind.OhMyPi => _ohMyPiMagenta,
		AgentKind.Pi => _piCoral,
		AgentKind.Kiki => _kikiVermilion,
		AgentKind.Gemini => _geminiBlue,
		AgentKind.Copilot => _copilotGreen,
		AgentKind.QwenCode => _qwenBlue,
		AgentKind.KimiCode => _kimiCodeBlue,
		AgentKind.DeepSeekHarness => _deepSeekIndigo,
		AgentKind.OpenCode => _openCodeMono,
		AgentKind.ZCode => _zCodeWhite,
		AgentKind.Custom => _customAgentPalette[0],
		_ => _customAgentPurple,
	};

	// Monochrome marks flip to dark ink on the pure-white surface.
	private SKColor ResolveAgentColorForTheme(SKColor color) =>
		Theme.LightSurface && color.Red >= 235 && color.Green >= 235 && color.Blue >= 235
			? GetForegroundColor().WithAlpha(color.Alpha)
			: color;

	private static SKColor GetAgentSessionColor(AgentSession session)
	{
		if (session.Agent != AgentKind.Custom || session.Label.Length <= 0)
			return GetAgentKindColor(session.Agent);
		return _customAgentPalette[(uint)IslandPaintColors.PaletteSeed(session.Label.ToLowerInvariant()) % (uint)_customAgentPalette.Length];
	}

	private static GlimbarIcon GetAgentToolIcon(AgentToolKind toolKind) => toolKind switch
	{
		AgentToolKind.Editing => GlimbarIcon.SquarePen,
		AgentToolKind.Reading => GlimbarIcon.File,
		AgentToolKind.Command => GlimbarIcon.Terminal,
		AgentToolKind.Searching => GlimbarIcon.Search,
		AgentToolKind.Web => GlimbarIcon.Globe,
		AgentToolKind.Subagent => GlimbarIcon.Rocket,
		AgentToolKind.Planning => GlimbarIcon.Clipboard,
		AgentToolKind.Asking => GlimbarIcon.Bell,
		AgentToolKind.Thinking => GlimbarIcon.Cpu,
		_ => GlimbarIcon.Puzzle,
	};

	private static string GetAgentToolLabel(AgentToolKind toolKind) => toolKind switch
	{
		AgentToolKind.Editing => GlimbarLocalization.Translate("Editing"),
		AgentToolKind.Reading => GlimbarLocalization.Translate("Reading"),
		AgentToolKind.Command => GlimbarLocalization.Translate("A command"),
		AgentToolKind.Searching => GlimbarLocalization.Translate("Searching the code"),
		AgentToolKind.Web => GlimbarLocalization.Translate("On the web"),
		AgentToolKind.Subagent => GlimbarLocalization.Translate("A subagent"),
		AgentToolKind.Planning => GlimbarLocalization.Translate("Planning"),
		_ => GlimbarLocalization.Translate("A tool"),
	};

	private void DrawAgentListRow(SKCanvas canvas, SKRect rect, AgentSession session, string subtitle, bool isCompact, int index, float opacity, DateTimeOffset time)
	{
		SKPoint? pointer = GetPanelPointer();
		float hover = GetHitAlpha(IslandHit.AgentRow, IsPointInRect(pointer, rect), index);
		float press = GetHitScale(IslandHit.AgentRow, IsPressedHit(IslandHit.AgentRow, pointer, rect, index), index);
		RegisterHit(IslandHit.AgentRow, rect, index);
		SKColor agentColor = GetAgentSessionColor(session);
		bool isWaiting = session.State == AgentState.Waiting;
		canvas.Save();
		float scale = 1f - 0.03f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		float radius = ScaleByPanelFactor(13f);
		_fillPaint.Color = isWaiting
			? IslandPaintColors.WaitingAmber.WithAlpha((byte)((28f + 10f * hover) * opacity))
			: session.State == AgentState.Error
				? _dangerRed.WithAlpha((byte)((22f + 10f * hover) * opacity))
				: GetContrastColor().WithAlpha((byte)((16f + 10f * hover) * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);
		if (isWaiting)
		{
			_hairlineStrokePaint.StrokeWidth = 1f;
			_hairlineStrokePaint.Color = IslandPaintColors.WaitingAmber.WithAlpha((byte)(140f * opacity));
			DrawRoundRect(canvas, SKRect.Inflate(rect, -0.5f, -0.5f), ScaleByPanelFactor(12.5f), _hairlineStrokePaint);
		}
		if (session.State == AgentState.Working)
			DrawAgentWorkingHighlight(canvas, rect, radius, agentColor, opacity);
		SKRect avatar = SKRect.Create(rect.Left + 8f, rect.MidY - 14f, 28f, 28f);
		DrawAgentAvatar(canvas, avatar, session, isCompact, opacity, true);
		float textRight = rect.Right - 11f;
		string elapsed = FormatShortDuration(time - session.Since);
		_textPaint.Color = GetMutedTextColor(140, opacity);
		DrawText(canvas, elapsed, textRight, rect.Top + 17f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		float projectWidth = 0f;
		if (session.Project.Length > 0)
		{
			string projectLabel = EllipsizeText(session.Project, _captionFont, 92f);
			projectWidth = MeasureTextWidth(_captionFont, projectLabel) + 14f;
			_textPaint.Color = GetMutedTextColor(115, opacity);
			DrawText(canvas, projectLabel, textRight, rect.Top + 32f, SKTextAlign.Right, _captionFont, _textPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Folder, textRight - projectWidth + 5f, rect.Top + 28f, 10f, GetForegroundColor().WithAlpha((byte)(96f * opacity)));
		}
		float textLeft = avatar.Right + 11f;
		string title = subtitle.Length > 0 ? subtitle
			: session.Project.Length > 0 ? session.Project : GetAgentDisplayName(session);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(242f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, textRight - MeasureTextWidth(_monoCaptionFont, elapsed) - 10f - textLeft), textLeft, rect.Top + 17f, SKTextAlign.Left, _bodyFont, _textPaint);
		var (statusIcon, statusText, statusInk) = GetAgentStatusLine(session, isCompact, agentColor, opacity);
		IconPainter.DrawCenteredIcon(canvas, statusIcon, textLeft + 5f, rect.Top + 28f, 11f, statusInk);
		_textPaint.Color = statusInk;
		DrawText(canvas, EllipsizeText(statusText, _captionFont, textRight - projectWidth - 8f - (textLeft + 15f)), textLeft + 15f, rect.Top + 32f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Restore();
	}

	private (GlimbarIcon Icon, string Line, SKColor Ink) GetAgentStatusLine(AgentSession session, bool isCompact, SKColor color, float opacity)
	{
		if (isCompact)
		{
			return (Icon: GlimbarIcon.Check,
				Line: session.State == AgentState.Done ? GlimbarLocalization.Translate("Finished just now") : GlimbarLocalization.Translate("Finished, click to read"),
				Ink: AdaptAgentColorToTheme(_successGreen, 0f).WithAlpha((byte)(240f * opacity)));
		}
		return session.State switch
		{
			AgentState.Working => (GetAgentToolIcon(AgentStateSummary.ClassifyTool(session.State, session.Detail)), GetAgentStatusText(session), AdaptAgentColorToTheme(color, 0.45f).WithAlpha((byte)(240f * opacity))),
			AgentState.Waiting => (GlimbarIcon.Bell, GetAgentStatusText(session), AdaptAgentColorToTheme(IslandPaintColors.WaitingAmber, 0f).WithAlpha((byte)(240f * opacity))),
			AgentState.Error => (GlimbarIcon.AlertTriangle, GetAgentStatusText(session), AdaptAgentColorToTheme(_dangerRed, 0f).WithAlpha((byte)(240f * opacity))),
			AgentState.Unknown => (GlimbarIcon.Clock, GetAgentStatusText(session), GetMutedTextColor(153, opacity)),
			_ => (GlimbarIcon.Message, GlimbarLocalization.Translate("Ready for you"), GetMutedTextColor(140, opacity)),
		};
	}

	private void DrawAgentWorkingHighlight(SKCanvas canvas, SKRect cardBounds, float radius, SKColor color, float opacity)
	{
		canvas.Save();
		ClipRoundRect(canvas, cardBounds, radius);
		SKRect strip = new SKRect(cardBounds.Left, cardBounds.Bottom - 2f, cardBounds.Right, cardBounds.Bottom);
		_fillPaint.Color = color.WithAlpha((byte)(48f * opacity));
		canvas.DrawRect(strip, _fillPaint);
		float progress = ReduceMotion ? 0.5f : (float)(_animationClock * 0.45 % 1.0);
		float highlightX = cardBounds.Left - 90f + (cardBounds.Width + 180f) * progress;
		SKColor highlightColor = color.WithAlpha((byte)(255f * opacity));
		if (_agentHighlightShader is null || _agentHighlightKey != highlightColor)
		{
			_agentHighlightShader?.Dispose();
			_agentHighlightColors[0] = highlightColor.WithAlpha(0);
			_agentHighlightColors[1] = highlightColor;
			_agentHighlightColors[2] = highlightColor.WithAlpha(0);
			_agentHighlightShader = SKShader.CreateLinearGradient(new SKPoint(-90f, 0f), new SKPoint(90f, 0f),
				_agentHighlightColors, SKShaderTileMode.Clamp);
			_agentHighlightKey = highlightColor;
		}
		canvas.Save();
		canvas.Translate(highlightX, 0f);
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = _agentHighlightShader;
		canvas.DrawRect(SKRect.Create(-90f, strip.Top, 180f, strip.Height), _fillPaint);
		_fillPaint.Shader = null;
		canvas.Restore();
		canvas.Restore();
		if (!ReduceMotion)
			RequestAnimationFrameIfMotionEnabled("DrawWorkingFoot");
	}

	internal static string FormatShortDuration(TimeSpan duration)
	{
		if (duration < TimeSpan.Zero)
			duration = TimeSpan.Zero;
		if (duration.TotalSeconds < 60.0)
			return $"{(int)duration.TotalSeconds}s";
		if (duration.TotalMinutes < 60.0)
			return $"{(int)duration.TotalMinutes}m";
		return $"{(int)duration.TotalHours}h {duration.Minutes}m";
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		_actionBarLayout = null;
		_actionBarKeyValid = false;
		if (releaseSurfaces)
			DisposeResources();
	}

	internal override void DisposeResources()
	{
		_actionBarLayout = null;
		_actionBarKeyValid = false;
		_agentHighlightShader?.Dispose();
		_agentHighlightShader = null;
		DisposeAvatarResources();
	}
}
