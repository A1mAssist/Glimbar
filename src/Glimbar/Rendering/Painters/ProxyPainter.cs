using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Proxy;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class ProxyPainter
{
	private const float NodeRowHeight = 28f;
	private const float ModeTransitionSeconds = 0.24f;
	internal static readonly SKSize WidgetSize = new(304f, 208f);
	private SKRect _scrollTrack;
	private float _modePosition = -1f;
	private float _modeStartPosition = -1f;
	private int _modeTargetIndex = -1;
	private double _modeTransitionStartedAt;

	internal int VisibleRows { get; private set; } = 3;

	internal int NodeCount { get; private set; }

	internal bool ModeAnimating { get; private set; }

	internal static int WidgetNodeRows
	{
		get
		{
			GetWidgetLayout(SKRect.Create(WidgetSize.Width, WidgetSize.Height),
				out _, out _, out _, out _, out SKRect lower);
			return GetNodeRowCapacity(lower.Height);
		}
	}

	internal void DrawPanel(SKCanvas canvas, SKRect bounds, float opacity, ProxySnapshot? proxy,
		bool listOpen, int scroll, SKPoint? pointer, IProxyPaintContext context)
	{
		ProxySnapshot snapshot = proxy ?? ProxySnapshot.Disabled;
		ModeAnimating = false;
		NodeCount = snapshot.Nodes.Count;
		VisibleRows = 3;
		_scrollTrack = default;
		SKRect body = new(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		if (!snapshot.IsConnected)
		{
			DrawUnavailable(canvas, body, snapshot, opacity, pointer, context);
			return;
		}

		float left = body.Left;
		float right = body.Right;
		float headerY = body.Top + 10f;
		context.FillPaint.Color = context.SuccessGreen.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(left + 4f, headerY - 3f, 3.5f, context.FillPaint);
		DrawHeader(canvas, left + 14f, right, headerY, snapshot, opacity, context);

		SKRect modeRect = new(left, body.Top + 21f, right, body.Top + 47f);
		DrawModeSelector(canvas, modeRect, snapshot, opacity, pointer, context);

		SKRect nodeRect = new(left, modeRect.Bottom + 4f, right, modeRect.Bottom + 43f);
		DrawNodeRow(canvas, nodeRect, snapshot, listOpen, opacity, pointer, context);

		SKRect lowerRect = new(left, nodeRect.Bottom + 6f, right, body.Bottom);
		if (listOpen)
			DrawNodeList(canvas, lowerRect, snapshot, scroll, opacity, pointer, context);
		else
			DrawTraffic(canvas, lowerRect, snapshot, opacity, context);
	}

	internal void DrawWidget(SKCanvas canvas, SKRect bounds, float opacity, ProxySnapshot? proxy,
		bool listOpen, int scroll, SKPoint? pointer, IProxyPaintContext context)
	{
		ModeAnimating = false;
		if (bounds.Height < 140f)
		{
			DrawCompactWidget(canvas, bounds, opacity, proxy, context);
			return;
		}
		ProxySnapshot snapshot = proxy ?? ProxySnapshot.Disabled;
		GetWidgetLayout(bounds, out SKRect body, out float headerY,
			out SKRect modeRect, out SKRect nodeRect, out SKRect lowerRect);
		if (!snapshot.IsConnected)
		{
			DrawUnavailable(canvas, body, snapshot, opacity, pointer, context);
			return;
		}
		context.FillPaint.Color = context.SuccessGreen.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(body.Left + 4f, headerY - 3f, 3.5f, context.FillPaint);
		DrawHeader(canvas, body.Left + 14f, body.Right, headerY, snapshot, opacity, context);
		DrawModeSelector(canvas, modeRect, snapshot, opacity, pointer, context);
		DrawNodeRow(canvas, nodeRect, snapshot, listOpen, opacity, pointer, context);
		if (listOpen)
			DrawNodeList(canvas, lowerRect, snapshot, scroll, opacity, pointer, context);
		else
			DrawTraffic(canvas, lowerRect, snapshot, opacity, context);
	}

	private static void GetWidgetLayout(SKRect bounds, out SKRect body, out float headerY,
		out SKRect modeRect, out SKRect nodeRect, out SKRect lowerRect)
	{
		const float inset = 12f;
		body = new SKRect(bounds.Left + inset, bounds.Top + 8f, bounds.Right - inset, bounds.Bottom - inset);
		headerY = body.Top + 10f;
		modeRect = new SKRect(body.Left, body.Top + 20f, body.Right, body.Top + 44f);
		nodeRect = new SKRect(body.Left, modeRect.Bottom + 4f, body.Right, modeRect.Bottom + 40f);
		lowerRect = new SKRect(body.Left, nodeRect.Bottom + 5f, body.Right, body.Bottom);
	}

	private static void DrawCompactWidget(SKCanvas canvas, SKRect bounds, float opacity, ProxySnapshot? proxy,
		IProxyPaintContext context)
	{
		ProxySnapshot snapshot = proxy ?? ProxySnapshot.Disabled;
		float left = bounds.Left + 10f;
		float right = bounds.Right - 10f;
		float headerY = bounds.Top + 23f;
		float detailY = bounds.Bottom - 11f;
		if (!snapshot.IsConnected)
		{
			(string title, string hint, GlimbarIcon icon) = GetUnavailableInfo(snapshot);
			IconPainter.DrawCenteredIcon(canvas, icon, left + 6f, headerY - 4f, 13f,
				context.MutedTextColor(180, opacity));
			context.TextPaint.Color = context.ForegroundColor.WithAlpha((byte)(230f * opacity));
			context.DrawText(canvas, context.EllipsizeText(title, context.CaptionFont, right - left - 18f),
				left + 18f, headerY, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
			context.TextPaint.Color = context.MutedTextColor(150, opacity);
			context.DrawText(canvas, context.EllipsizeText(hint, context.CaptionFont, right - left - 18f),
				left + 18f, detailY, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
			return;
		}
		string mode = GetModeName(snapshot.Mode);
		float modeWidth = context.MeasureTextWidth(context.CaptionFont, mode);
		context.FillPaint.Color = context.SuccessGreen.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(left + 4f, headerY - 3.5f, 3f, context.FillPaint);
		context.TextPaint.Color = context.ForegroundColor.WithAlpha((byte)(230f * opacity));
		string titleText = GetClientName(snapshot.Client);
		context.DrawText(canvas, context.EllipsizeText(titleText, context.CaptionFont,
				right - left - 20f - modeWidth - 8f),
			left + 14f, headerY, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
		context.TextPaint.Color = context.AccentColor.WithAlpha((byte)(230f * opacity));
		context.DrawText(canvas, mode, right, headerY, SKTextAlign.Right, context.CaptionFont, context.TextPaint);

		string nodeName = snapshot.CurrentNode.Length > 0
			? snapshot.CurrentNode
			: GlimbarLocalization.Translate("No nodes available");
		string delay = snapshot.CurrentDelayMs is { } delayMs
			? $"{delayMs} ms"
			: snapshot.DelayTesting ? GlimbarLocalization.Translate("Testing…") : "";
		float delayWidth = delay.Length > 0
			? context.MeasureTextWidth(context.MonoCaptionFont, delay) + 8f : 0f;
		context.TextPaint.Color = snapshot.CurrentNode.Length > 0
			? context.ForegroundColor.WithAlpha((byte)(228f * opacity))
			: context.MutedTextColor(150, opacity);
		context.DrawText(canvas, context.EllipsizeText(nodeName, context.CaptionFont, right - left - delayWidth),
			left, detailY, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
		if (delay.Length > 0)
		{
			context.TextPaint.Color = GetDelayColor(snapshot.CurrentDelayMs, opacity, context);
			context.DrawText(canvas, delay, right, detailY, SKTextAlign.Right, context.MonoCaptionFont,
				context.TextPaint);
		}
	}

	private static (string Title, string Hint, GlimbarIcon Icon) GetUnavailableInfo(ProxySnapshot snapshot)
	{
		return snapshot.State switch
		{
			ProxyConnectionState.Connecting => (GlimbarLocalization.Translate("Connecting…"),
				GlimbarLocalization.Translate("Looking for a supported proxy app"), GlimbarIcon.Radio),
			ProxyConnectionState.Unauthorized => (GlimbarLocalization.Translate("Controller secret rejected"),
				GlimbarLocalization.Translate("Update the controller secret in Settings."), GlimbarIcon.Lock),
			ProxyConnectionState.Unavailable => (GlimbarLocalization.Translate("Controller not responding"),
				GlimbarLocalization.Translate("Check the app or set the controller address in Settings."), GlimbarIcon.AlertTriangle),
			ProxyConnectionState.Disabled => (GlimbarLocalization.Translate("Proxy control"),
				GlimbarLocalization.Translate("Turn it on in Settings > Panels."), GlimbarIcon.Globe),
			_ => (GlimbarLocalization.Translate("Not connected"),
				GlimbarLocalization.Translate("Open a supported proxy app or set its controller in Settings."), GlimbarIcon.WifiOff)
		};
	}

	private static void DrawUnavailable(SKCanvas canvas, SKRect body, ProxySnapshot snapshot, float opacity,
		SKPoint? pointer, IProxyPaintContext context)
	{
		(string title, string hint, GlimbarIcon icon) = GetUnavailableInfo(snapshot);
		float centerX = body.MidX;
		float iconY = body.MidY - 32f;
		context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(24f * opacity));
		canvas.DrawCircle(centerX, iconY, 18f, context.FillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, centerX, iconY, 19f,
			context.ForegroundColor.WithAlpha((byte)(220f * opacity)));
		context.TextPaint.Color = context.ForegroundColor.WithAlpha((byte)(240f * opacity));
		context.DrawText(canvas, context.EllipsizeText(title, context.BodyFont, body.Width - 16f), centerX,
			iconY + 37f, SKTextAlign.Center, context.BodyFont, context.TextPaint);
		context.TextPaint.Color = context.MutedTextColor(160, opacity);
		context.DrawText(canvas, context.EllipsizeText(hint, context.CaptionFont, body.Width - 16f), centerX,
			iconY + 54f, SKTextAlign.Center, context.CaptionFont, context.TextPaint);

		bool showRetry = snapshot.State is not (ProxyConnectionState.Connecting or ProxyConnectionState.Disabled);
		float buttonWidth = 72f;
		float gap = 8f;
		float totalWidth = showRetry ? buttonWidth * 2f + gap : buttonWidth;
		float buttonLeft = centerX - totalWidth / 2f;
		float buttonTop = body.Bottom - 29f;
		if (showRetry)
		{
			DrawButton(canvas, SKRect.Create(buttonLeft, buttonTop, buttonWidth, 26f),
				GlimbarLocalization.Translate("Retry"), IslandHit.ProxyRetry, 0, opacity, pointer, true, false, context);
			buttonLeft += buttonWidth + gap;
		}
		DrawButton(canvas, SKRect.Create(buttonLeft, buttonTop, buttonWidth, 26f),
			GlimbarLocalization.Translate("Settings"), IslandHit.ProxySettings, 0, opacity, pointer, true, false, context);
	}

	private static void DrawHeader(SKCanvas canvas, float left, float right, float baseline, ProxySnapshot snapshot,
		float opacity, IProxyPaintContext context)
	{
		string clientName = GetClientName(snapshot.Client);
		string systemProxy = GlimbarLocalization.Translate("System proxy") + " " +
			GlimbarLocalization.Translate(snapshot.SystemProxyEnabled ? "On" : "Off");
		context.TextPaint.Color = snapshot.SystemProxyEnabled
			? context.SuccessGreen.WithAlpha((byte)(220f * opacity))
			: context.MutedTextColor(142, opacity);
		context.DrawText(canvas, systemProxy, right, baseline, SKTextAlign.Right, context.CaptionFont,
			context.TextPaint);
		float statusWidth = context.MeasureTextWidth(context.CaptionFont, systemProxy) + 12f;
		float available = MathF.Max(24f, right - left - statusWidth);
		context.TextPaint.Color = context.ForegroundColor.WithAlpha((byte)(232f * opacity));
		context.DrawText(canvas, context.EllipsizeText(clientName, context.CaptionFont, available), left, baseline,
			SKTextAlign.Left, context.CaptionFont, context.TextPaint);
	}

	private void DrawModeSelector(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, float opacity,
		SKPoint? pointer, IProxyPaintContext context)
	{
		float radius = context.ScaleByPanelFactor(10f);
		context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(18f * opacity));
		context.DrawRoundRect(canvas, rect, radius, context.FillPaint);
		const float inset = 3f;
		const float gap = 3f;
		float segmentWidth = (rect.Width - inset * 2f - gap * 2f) / 3f;
		float segmentStride = segmentWidth + gap;
		float segmentsLeft = rect.Left + inset;
		ProxyMode[] modes = [ProxyMode.Rule, ProxyMode.Global, ProxyMode.Direct];
		int selectedIndex = 0;
		while (selectedIndex < modes.Length && modes[selectedIndex] != snapshot.Mode)
			selectedIndex++;
		if (selectedIndex >= modes.Length)
			selectedIndex = 0;

		// Timestamp-based so main panel and desktop widget frames share one smooth transition.
		double now = context.AnimationClock;
		if (_modePosition < 0f || _modeTargetIndex < 0)
		{
			_modePosition = _modeStartPosition = selectedIndex;
			_modeTargetIndex = selectedIndex;
			_modeTransitionStartedAt = now;
		}
		else if (selectedIndex != _modeTargetIndex)
		{
			_modeStartPosition = _modePosition;
			_modeTargetIndex = selectedIndex;
			_modeTransitionStartedAt = now;
		}
		float progress = context.ReduceMotion ? 1f
			: (float)Math.Clamp((now - _modeTransitionStartedAt) / ModeTransitionSeconds, 0.0, 1.0);
		float eased = 1f - MathF.Pow(1f - progress, 3f);
		_modePosition = _modeStartPosition + (selectedIndex - _modeStartPosition) * eased;
		if (progress < 1f && MathF.Abs(_modePosition - selectedIndex) > 0.001f)
		{
			ModeAnimating = true;
			if (!context.RenderingWidget) context.RequestRedraw();
		}
		else
		{
			_modePosition = selectedIndex;
		}

		Span<float> hovers = stackalloc float[modes.Length];
		for (int index = 0; index < modes.Length; index++)
		{
			SKRect segment = SKRect.Create(segmentsLeft + index * segmentStride,
				rect.Top + inset, segmentWidth, rect.Height - inset * 2f);
			float hover = !snapshot.Busy
				? context.GetHitAlpha(IslandHit.ProxyMode, context.IsPointInRect(pointer, segment), index)
				: 0f;
			hovers[index] = hover;
			if (index != selectedIndex && hover > 0.01f)
			{
				context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(20f * hover * opacity));
				context.DrawRoundRect(canvas, segment, context.ScaleByPanelFactor(8f), context.FillPaint);
			}
		}
		SKRect pill = SKRect.Create(segmentsLeft + _modePosition * segmentStride, rect.Top + inset,
			segmentWidth, rect.Height - inset * 2f);
		context.FillPaint.Color = context.AccentColor.WithAlpha((byte)((54f + 14f * hovers[selectedIndex]) * opacity));
		context.DrawRoundRect(canvas, pill, context.ScaleByPanelFactor(8f), context.FillPaint);

		for (int index = 0; index < modes.Length; index++)
		{
			SKRect segment = SKRect.Create(segmentsLeft + index * segmentStride,
				rect.Top + inset, segmentWidth, rect.Height - inset * 2f);
			float hover = hovers[index];
			float press = !context.RenderingWidget && !snapshot.Busy ? context.GetHitScale(IslandHit.ProxyMode,
				context.IsPressedHit(IslandHit.ProxyMode, pointer, segment, index), index) : 0f;
			canvas.Save();
			float scale = 1f - 0.04f * press;
			canvas.Scale(scale, scale, segment.MidX, segment.MidY);
			float weight = Math.Clamp(1f - MathF.Abs(index - _modePosition), 0f, 1f);
			SKColor muted = context.MutedTextColor((int)(154f + 52f * hover), opacity);
			SKColor active = context.ForegroundColor.WithAlpha((byte)(255f * opacity));
			byte inkAlpha = (byte)Math.Clamp((int)MathF.Round(muted.Alpha + (active.Alpha - muted.Alpha) * weight), 0, 255);
			context.TextPaint.Color = active.WithAlpha(inkAlpha);
			context.DrawText(canvas, GetModeName(modes[index]), segment.MidX, segment.MidY + 4f,
				SKTextAlign.Center, context.CaptionFont, context.TextPaint);
			canvas.Restore();
			if (!snapshot.Busy)
				context.RegisterHit(IslandHit.ProxyMode, segment, index);
		}
	}

	private static void DrawNodeRow(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, bool listOpen,
		float opacity, SKPoint? pointer, IProxyPaintContext context)
	{
		float radius = context.ScaleByPanelFactor(11f);
		context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(13f * opacity));
		context.DrawRoundRect(canvas, rect, radius, context.FillPaint);

		const float pad = 9f;
		const float buttonGap = 6f;
		const float textGap = 8f;
		const float buttonPadX = 11f;
		string delayLabel = snapshot.DelayTesting
			? GlimbarLocalization.Translate("Testing…")
			: GlimbarLocalization.Translate("Test delay");
		string listLabel = GlimbarLocalization.Translate("Nodes");
		// Fit button labels at their measured width; a fixed width would ellipsize short translations.
		float delayButtonWidth = MathF.Ceiling(MathF.Max(
			context.MeasureTextWidth(context.CaptionFont, GlimbarLocalization.Translate("Test delay")),
			context.MeasureTextWidth(context.CaptionFont, GlimbarLocalization.Translate("Testing…")))) + buttonPadX * 2f;
		float listButtonWidth = MathF.Ceiling(context.MeasureTextWidth(context.CaptionFont, listLabel)) + buttonPadX * 2f;
		SKRect listButton = SKRect.Create(rect.Right - pad - listButtonWidth, rect.Top + 6f,
			listButtonWidth, rect.Height - 12f);
		SKRect delayButton = SKRect.Create(listButton.Left - buttonGap - delayButtonWidth, rect.Top + 6f,
			delayButtonWidth, rect.Height - 12f);

		float textRight = delayButton.Left - textGap;
		string nodeName = snapshot.CurrentNode.Length > 0
			? snapshot.CurrentNode
			: GlimbarLocalization.Translate("No nodes available");
		string meta = GlimbarLocalization.Translate("Node");
		if (snapshot.CurrentDelayMs is { } delay)
			meta += $" · {delay} ms";
		else if (snapshot.DelayTesting)
			meta += " · " + GlimbarLocalization.Translate("Testing…");
		context.TextPaint.Color = context.MutedTextColor(142, opacity);
		context.DrawText(canvas, context.EllipsizeText(meta, context.CaptionFont, textRight - rect.Left - pad),
			rect.Left + pad, rect.Top + 12f, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
		context.TextPaint.Color = snapshot.CurrentNode.Length > 0
			? context.ForegroundColor.WithAlpha((byte)(240f * opacity))
			: context.MutedTextColor(150, opacity);
		context.DrawText(canvas, context.EllipsizeText(nodeName, context.BodyFont, textRight - rect.Left - pad),
			rect.Left + pad, rect.Top + 30f, SKTextAlign.Left, context.BodyFont, context.TextPaint);

		bool canTest = !snapshot.Busy && snapshot.CurrentNode.Length > 0;
		DrawButton(canvas, delayButton, delayLabel, IslandHit.ProxyDelay, 0, opacity, pointer, canTest, false, context);
		DrawButton(canvas, listButton, listLabel, IslandHit.ProxyList, 0,
			opacity, pointer, !snapshot.Busy, listOpen, context);
	}

	private void DrawNodeList(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, int scroll,
		float opacity, SKPoint? pointer, IProxyPaintContext context)
	{
		float radius = context.ScaleByPanelFactor(11f);
		context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(13f * opacity));
		context.DrawRoundRect(canvas, rect, radius, context.FillPaint);
		IReadOnlyList<ProxyNodeInfo> nodes = snapshot.Nodes;
		if (nodes.Count == 0)
		{
			if (!context.RenderingWidget) _scrollTrack = default;
			context.TextPaint.Color = context.MutedTextColor(150, opacity);
			context.DrawText(canvas, GlimbarLocalization.Translate("No nodes available"), rect.MidX, rect.MidY + 4f,
				SKTextAlign.Center, context.CaptionFont, context.TextPaint);
			return;
		}

		int rowCapacity = GetNodeRowCapacity(rect.Height);
		if (!context.RenderingWidget) VisibleRows = rowCapacity;
		int firstIndex = Math.Clamp(scroll, 0, Math.Max(0, nodes.Count - rowCapacity));
		int visibleCount = Math.Min(rowCapacity, nodes.Count - firstIndex);
		float rowsTop = rect.Top + 4f;
		bool hasScrollbar = nodes.Count > rowCapacity;
		float rowRight = hasScrollbar ? rect.Right - 11f : rect.Right - 5f;
		for (int row = 0; row < visibleCount; row++)
		{
			int nodeIndex = firstIndex + row;
			ProxyNodeInfo node = nodes[nodeIndex];
			SKRect rowRect = SKRect.Create(rect.Left + 5f, rowsTop + row * NodeRowHeight,
				rowRight - rect.Left - 5f, NodeRowHeight - 2f);
			float hover = !snapshot.Busy
				? context.GetHitAlpha(IslandHit.ProxyNode, context.IsPointInRect(pointer, rowRect), nodeIndex)
				: 0f;
			if (node.IsCurrent)
			{
				context.FillPaint.Color = context.AccentColor.WithAlpha((byte)((38f + 10f * hover) * opacity));
				context.DrawRoundRect(canvas, rowRect, context.ScaleByPanelFactor(7f), context.FillPaint);
			}
			else if (hover > 0.01f)
			{
				context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(22f * hover * opacity));
				context.DrawRoundRect(canvas, rowRect, context.ScaleByPanelFactor(7f), context.FillPaint);
			}

			string delayText = node.DelayMs is { } delay ? $"{delay} ms" : "—";
			float delayWidth = context.MeasureTextWidth(context.MonoCaptionFont, "9999 ms") + 2f;
			float nameWidth = MathF.Max(20f, rowRect.Width - delayWidth - 18f);
			context.TextPaint.Color = node.IsCurrent
				? context.ForegroundColor.WithAlpha((byte)(255f * opacity))
				: context.ForegroundColor.WithAlpha((byte)(220f * opacity));
			context.DrawText(canvas, context.EllipsizeText(node.Name, context.CaptionFont, nameWidth),
				rowRect.Left + 8f, rowRect.MidY + 4f, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
			context.TextPaint.Color = GetDelayColor(node.DelayMs, opacity, context);
			context.DrawText(canvas, delayText, rowRect.Right - 7f, rowRect.MidY + 4f,
				SKTextAlign.Right, context.MonoCaptionFont, context.TextPaint);
			if (!snapshot.Busy)
				context.RegisterHit(IslandHit.ProxyNode, rowRect, nodeIndex);
		}

		if (hasScrollbar)
		{
			SKRect track = SKRect.Create(rect.Right - 6f, rect.Top + 6f, 3f, rect.Height - 12f);
			SKRect hitBounds = SKRect.Inflate(track, 4f, 2f);
			float hover = context.GetHitAlpha(IslandHit.ProxyScroll, context.IsPointInRect(pointer, hitBounds));
			if (!context.RenderingWidget) _scrollTrack = track;
			context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)((24f + 10f * hover) * opacity));
			context.DrawRoundRect(canvas, track, 1.5f, context.FillPaint);
			float thumbHeight = MathF.Max(14f, track.Height * rowCapacity / nodes.Count);
			float scrollProgress = nodes.Count > rowCapacity ? (float)firstIndex / (nodes.Count - rowCapacity) : 0f;
			float thumbTop = track.Top + (track.Height - thumbHeight) * scrollProgress;
			context.FillPaint.Color = context.ForegroundColor.WithAlpha((byte)((120f + 65f * hover) * opacity));
			context.DrawRoundRect(canvas, SKRect.Create(track.Left, thumbTop, track.Width, thumbHeight), 1.5f,
				context.FillPaint);
			context.RegisterHit(IslandHit.ProxyScroll, hitBounds);
		}
		else if (!context.RenderingWidget) _scrollTrack = default;
	}

	private static int GetNodeRowCapacity(float height) =>
		Math.Max(1, (int)((height - 8f) / NodeRowHeight));

	internal int ScrollOffset(float pointerY, int currentOffset)
	{
		if (_scrollTrack.IsEmpty || NodeCount <= VisibleRows ||
			VisibleRows < 1 || _scrollTrack.Height <= 0f)
			return currentOffset;
		float progress = Math.Clamp((pointerY - _scrollTrack.Top) / _scrollTrack.Height, 0f, 1f);
		return WidgetRowMetrics.OffsetForProgress(progress, NodeCount, VisibleRows);
	}

	private static void DrawTraffic(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, float opacity,
		IProxyPaintContext context)
	{
		float radius = context.ScaleByPanelFactor(11f);
		context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(13f * opacity));
		context.DrawRoundRect(canvas, rect, radius, context.FillPaint);

		float halfWidth = rect.Width / 2f;
		string downloadRate = TransferRateFormatter.FormatRate(snapshot.DownloadBytesPerSecond, context.NetworkInBits);
		string uploadRate = TransferRateFormatter.FormatRate(snapshot.UploadBytesPerSecond, context.NetworkInBits);
		string download = GlimbarLocalization.Translate("Download") + "  " + downloadRate;
		if (context.MeasureTextWidth(context.CaptionFont, download) > halfWidth - 24f)
			download = "↓  " + downloadRate;
		string upload = GlimbarLocalization.Translate("Upload") + "  " + uploadRate;
		if (context.MeasureTextWidth(context.CaptionFont, upload) > halfWidth - 24f)
			upload = "↑  " + uploadRate;
		context.FillPaint.Color = context.SuccessGreen.WithAlpha((byte)(230f * opacity));
		canvas.DrawCircle(rect.Left + 8f, rect.Top + 13f, 3f, context.FillPaint);
		context.FillPaint.Color = context.ConnectivityBlue.WithAlpha((byte)(230f * opacity));
		canvas.DrawCircle(rect.MidX + 7f, rect.Top + 13f, 3f, context.FillPaint);
		context.TextPaint.Color = context.ForegroundColor.WithAlpha((byte)(222f * opacity));
		context.DrawText(canvas, context.EllipsizeText(download, context.CaptionFont, halfWidth - 22f),
			rect.Left + 15f, rect.Top + 17f, SKTextAlign.Left, context.CaptionFont, context.TextPaint);
		context.DrawText(canvas, context.EllipsizeText(upload, context.CaptionFont, halfWidth - 21f),
			rect.MidX + 14f, rect.Top + 17f, SKTextAlign.Left, context.CaptionFont, context.TextPaint);

		SKRect plot = new(rect.Left + 8f, rect.Top + 25f, rect.Right - 8f, rect.Bottom - 8f);
		context.HairlineStrokePaint.StrokeWidth = 1f;
		for (int guide = 1; guide <= 2; guide++)
		{
			float guideY = plot.Top + plot.Height * guide / 3f;
			context.HairlineStrokePaint.Color = context.ContrastColor.WithAlpha((byte)(18f * opacity));
			canvas.DrawLine(plot.Left, guideY, plot.Right, guideY, context.HairlineStrokePaint);
		}
		float maxRate = 1f;
		foreach (float value in snapshot.DownloadSamples)
			maxRate = MathF.Max(maxRate, value);
		foreach (float value in snapshot.UploadSamples)
			maxRate = MathF.Max(maxRate, value);
		DrawSeries(canvas, plot, snapshot.DownloadSamples, maxRate, context.SuccessGreen, opacity, context);
		DrawSeries(canvas, plot, snapshot.UploadSamples, maxRate, context.ConnectivityBlue, opacity, context);

		string actionMessage = snapshot.ActionState switch
		{
			ProxyActionState.DelayTimedOut => GlimbarLocalization.Translate("Delay test timed out"),
			ProxyActionState.Unauthorized => GlimbarLocalization.Translate("Controller secret rejected"),
			ProxyActionState.Failed => GlimbarLocalization.Translate("Couldn't apply change"),
			_ => ""
		};
		if (actionMessage.Length > 0)
		{
			float textWidth = context.MeasureTextWidth(context.CaptionFont, actionMessage);
			float pillWidth = MathF.Min(rect.Width - 16f, textWidth + 14f);
			SKRect pill = SKRect.Create(rect.Right - pillWidth - 8f, rect.Bottom - 24f, pillWidth, 18f);
			context.FillPaint.Color = context.ContrastColor.WithAlpha((byte)(205f * opacity));
			context.DrawRoundRect(canvas, pill, context.ScaleByPanelFactor(8f), context.FillPaint);
			context.TextPaint.Color = context.DangerRed.WithAlpha((byte)(245f * opacity));
			context.DrawText(canvas, context.EllipsizeText(actionMessage, context.CaptionFont, pillWidth - 10f),
				pill.MidX, pill.MidY + 4f, SKTextAlign.Center, context.CaptionFont, context.TextPaint);
		}
	}

	private static void DrawSeries(SKCanvas canvas, SKRect plot, IReadOnlyList<float> samples,
		float maxRate, SKColor color, float opacity, IProxyPaintContext context)
	{
		if (samples.Count == 0)
			return;
		context.HairlineStrokePaint.StrokeWidth = 1.6f;
		context.HairlineStrokePaint.Color = color.WithAlpha((byte)(235f * opacity));
		if (samples.Count == 1)
		{
			float x = plot.Right;
			float y = plot.Bottom - Math.Clamp(samples[0] / maxRate, 0f, 1f) * plot.Height;
			context.FillPaint.Color = color.WithAlpha((byte)(235f * opacity));
			canvas.DrawCircle(x, y, 2f, context.FillPaint);
			return;
		}
		float step = plot.Width / Math.Max(1, samples.Count - 1);
		for (int index = 1; index < samples.Count; index++)
		{
			float x0 = plot.Left + step * (index - 1);
			float x1 = plot.Left + step * index;
			float y0 = plot.Bottom - Math.Clamp(samples[index - 1] / maxRate, 0f, 1f) * plot.Height;
			float y1 = plot.Bottom - Math.Clamp(samples[index] / maxRate, 0f, 1f) * plot.Height;
			canvas.DrawLine(x0, y0, x1, y1, context.HairlineStrokePaint);
		}
	}

	private static void DrawButton(SKCanvas canvas, SKRect rect, string label, IslandHit hit, int index,
		float opacity, SKPoint? pointer, bool enabled, bool selected, IProxyPaintContext context)
	{
		float hover = enabled ? context.GetHitAlpha(hit, context.IsPointInRect(pointer, rect), index) : 0f;
		float press = enabled && !context.RenderingWidget ? context.GetHitScale(hit,
			context.IsPressedHit(hit, pointer, rect, index), index) : 0f;
		canvas.Save();
		float scale = 1f - 0.05f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		context.FillPaint.Color = selected
			? context.AccentColor.WithAlpha((byte)((48f + 14f * hover) * opacity))
			: context.ContrastColor.WithAlpha((byte)((20f + 18f * hover) * opacity));
		context.DrawRoundRect(canvas, rect, context.ScaleByPanelFactor(8f), context.FillPaint);
		context.TextPaint.Color = enabled
			? (selected ? context.ForegroundColor : context.ForegroundColor.WithAlpha((byte)(228f * opacity)))
			: context.MutedTextColor(112, opacity);
		if (selected)
			context.TextPaint.Color = context.TextPaint.Color.WithAlpha((byte)(255f * opacity));
		context.DrawText(canvas, context.EllipsizeText(label, context.CaptionFont, rect.Width - 10f),
			rect.MidX, rect.MidY + 4f, SKTextAlign.Center, context.CaptionFont, context.TextPaint);
		canvas.Restore();
		if (enabled)
			context.RegisterHit(hit, rect, index);
	}

	private static SKColor GetDelayColor(int? delayMs, float opacity, IProxyPaintContext context)
	{
		if (delayMs is not { } delay)
			return context.MutedTextColor(136, opacity);
		SKColor color = delay < 100 ? context.SuccessGreen : delay < 200 ? context.WarningOrange : context.DangerRed;
		return color.WithAlpha((byte)(225f * opacity));
	}

	private static string GetClientName(ProxyClientKind client) => client switch
	{
		ProxyClientKind.ClashVergeRev => "Clash Verge Rev",
		ProxyClientKind.ClashParty => "Clash Party",
		ProxyClientKind.ClashNyanpasu => "Clash Nyanpasu",
		ProxyClientKind.FlClash => "FlClash",
		ProxyClientKind.Compatible => GlimbarLocalization.Translate("Clash API"),
		_ => GlimbarLocalization.Translate("Proxy")
	};

	private static string GetModeName(ProxyMode mode) => mode switch
	{
		ProxyMode.Global => GlimbarLocalization.Translate("Global"),
		ProxyMode.Direct => GlimbarLocalization.Translate("Direct"),
		_ => GlimbarLocalization.Translate("Rule")
	};
}
