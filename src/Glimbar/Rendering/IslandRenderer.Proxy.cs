using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Proxy;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private const float ProxyNodeRowHeight = 28f;

	public int ProxyVisibleRows { get; private set; } = 3;

	public int ProxyNodeCount { get; private set; }

	private void DrawProxyPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		ProxySnapshot snapshot = content.Proxy ?? ProxySnapshot.Disabled;
		ProxyNodeCount = snapshot.Nodes.Count;
		ProxyVisibleRows = 3;
		SKRect body = new(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		if (!snapshot.IsConnected)
		{
			DrawProxyUnavailable(canvas, body, snapshot, opacity);
			return;
		}

		SKPoint? pointer = GetPanelPointer();
		float left = body.Left;
		float right = body.Right;
		float headerY = body.Top + 10f;
		_fillPaint.Color = _successGreen.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(left + 4f, headerY - 3f, 3.5f, _fillPaint);
		DrawProxyHeader(canvas, left + 14f, right, headerY, snapshot, opacity);

		SKRect modeRect = new(left, body.Top + 21f, right, body.Top + 47f);
		DrawProxyModeSelector(canvas, modeRect, snapshot, opacity, pointer);

		SKRect nodeRect = new(left, modeRect.Bottom + 4f, right, modeRect.Bottom + 43f);
		DrawProxyNodeRow(canvas, nodeRect, snapshot, content.ProxyListOpen, opacity, pointer);

		SKRect lowerRect = new(left, nodeRect.Bottom + 6f, right, body.Bottom);
		if (content.ProxyListOpen)
			DrawProxyNodeList(canvas, lowerRect, snapshot, content.ProxyScroll, opacity, pointer);
		else
			DrawProxyTraffic(canvas, lowerRect, snapshot, opacity);
	}

	private void DrawProxyUnavailable(SKCanvas canvas, SKRect body, ProxySnapshot snapshot, float opacity)
	{
		string title;
		string hint;
		GlimbarIcon icon = GlimbarIcon.Globe;
		switch (snapshot.State)
		{
			case ProxyConnectionState.Connecting:
				title = GlimbarLocalization.Translate("Connecting…");
				hint = GlimbarLocalization.Translate("Looking for a supported proxy app");
				icon = GlimbarIcon.Radio;
				break;
			case ProxyConnectionState.Unauthorized:
				title = GlimbarLocalization.Translate("Controller secret rejected");
				hint = GlimbarLocalization.Translate("Update the controller secret in Settings.");
				icon = GlimbarIcon.Lock;
				break;
			case ProxyConnectionState.Unavailable:
				title = GlimbarLocalization.Translate("Controller not responding");
				hint = GlimbarLocalization.Translate("Check the app or set the controller address in Settings.");
				icon = GlimbarIcon.AlertTriangle;
				break;
			case ProxyConnectionState.Disabled:
				title = GlimbarLocalization.Translate("Proxy control");
				hint = GlimbarLocalization.Translate("Turn it on in Settings > Panels.");
				break;
			default:
				title = GlimbarLocalization.Translate("Not connected");
				hint = GlimbarLocalization.Translate("Open a supported proxy app or set its controller in Settings.");
				icon = GlimbarIcon.WifiOff;
				break;
		}
		float centerX = body.MidX;
		float iconY = body.MidY - 32f;
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(24f * opacity));
		canvas.DrawCircle(centerX, iconY, 18f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, centerX, iconY, 19f,
			GetForegroundColor().WithAlpha((byte)(220f * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, body.Width - 16f), centerX, iconY + 37f,
			SKTextAlign.Center, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(160, opacity);
		DrawText(canvas, EllipsizeText(hint, _captionFont, body.Width - 16f), centerX, iconY + 54f,
			SKTextAlign.Center, _captionFont, _textPaint);

		bool showRetry = snapshot.State is not (ProxyConnectionState.Connecting or ProxyConnectionState.Disabled);
		float buttonWidth = 72f;
		float gap = 8f;
		float totalWidth = showRetry ? buttonWidth * 2f + gap : buttonWidth;
		float buttonLeft = centerX - totalWidth / 2f;
		float buttonTop = body.Bottom - 29f;
		SKPoint? pointer = GetPanelPointer();
		if (showRetry)
		{
			DrawProxyButton(canvas, SKRect.Create(buttonLeft, buttonTop, buttonWidth, 26f),
				GlimbarLocalization.Translate("Retry"), IslandHit.ProxyRetry, 0, opacity, pointer, true, false);
			buttonLeft += buttonWidth + gap;
		}
		DrawProxyButton(canvas, SKRect.Create(buttonLeft, buttonTop, buttonWidth, 26f),
			GlimbarLocalization.Translate("Settings"), IslandHit.ProxySettings, 0, opacity, pointer, true, false);
	}

	private void DrawProxyHeader(SKCanvas canvas, float left, float right, float baseline, ProxySnapshot snapshot, float opacity)
	{
		string clientName = GetProxyClientName(snapshot.Client);
		string status = GlimbarLocalization.Translate("Connected");
		string systemProxy = GlimbarLocalization.Translate("System proxy") + " " +
			GlimbarLocalization.Translate(snapshot.SystemProxyEnabled ? "On" : "Off");
		_textPaint.Color = snapshot.SystemProxyEnabled
			? _successGreen.WithAlpha((byte)(220f * opacity))
			: GetMutedTextColor(142, opacity);
		DrawText(canvas, systemProxy, right, baseline, SKTextAlign.Right, _captionFont, _textPaint);
		float statusWidth = MeasureTextWidth(_captionFont, systemProxy) + 12f;
		float available = MathF.Max(24f, right - left - statusWidth);
		string title = clientName + " · " + status;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(232f * opacity));
		DrawText(canvas, EllipsizeText(title, _captionFont, available), left, baseline,
			SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawProxyModeSelector(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, float opacity, SKPoint? pointer)
	{
		float radius = ScaleByPanelFactor(10f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);
		const float inset = 3f;
		const float gap = 3f;
		float segmentWidth = (rect.Width - inset * 2f - gap * 2f) / 3f;
		ProxyMode[] modes = [ProxyMode.Rule, ProxyMode.Global, ProxyMode.Direct];
		for (int index = 0; index < modes.Length; index++)
		{
			SKRect segment = SKRect.Create(rect.Left + inset + index * (segmentWidth + gap),
				rect.Top + inset, segmentWidth, rect.Height - inset * 2f);
			bool selected = snapshot.Mode == modes[index];
			float hover = !snapshot.Busy ? GetHitAlpha(IslandHit.ProxyMode, IsPointInRect(pointer, segment), index) : 0f;
			float press = !snapshot.Busy ? GetHitScale(IslandHit.ProxyMode,
				IsPressedHit(IslandHit.ProxyMode, pointer, segment, index), index) : 0f;
			canvas.Save();
			float scale = 1f - 0.04f * press;
			canvas.Scale(scale, scale, segment.MidX, segment.MidY);
			if (selected || hover > 0.01f)
			{
				_fillPaint.Color = selected
					? GetAccentColor().WithAlpha((byte)((54f + 14f * hover) * opacity))
					: GetContrastColor().WithAlpha((byte)(20f * hover * opacity));
				DrawRoundRect(canvas, segment, ScaleByPanelFactor(8f), _fillPaint);
			}
			_textPaint.Color = selected
				? GetForegroundColor().WithAlpha((byte)(255f * opacity))
				: GetMutedTextColor((int)(154f + 52f * hover), opacity);
			DrawText(canvas, GetProxyModeName(modes[index]), segment.MidX, segment.MidY + 4f,
				SKTextAlign.Center, _captionFont, _textPaint);
			canvas.Restore();
			if (!snapshot.Busy)
				RegisterHit(IslandHit.ProxyMode, segment, index);
		}
	}

	private void DrawProxyNodeRow(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, bool listOpen,
		float opacity, SKPoint? pointer)
	{
		float radius = ScaleByPanelFactor(11f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(13f * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);

		const float pad = 9f;
		const float delayButtonWidth = 72f;
		const float listButtonWidth = 76f;
		const float gap = 6f;
		SKRect listButton = SKRect.Create(rect.Right - pad - listButtonWidth, rect.Top + 6f,
			listButtonWidth, rect.Height - 12f);
		SKRect delayButton = SKRect.Create(listButton.Left - gap - delayButtonWidth, rect.Top + 6f,
			delayButtonWidth, rect.Height - 12f);

		float textRight = delayButton.Left - 8f;
		string nodeName = snapshot.CurrentNode.Length > 0
			? snapshot.CurrentNode
			: GlimbarLocalization.Translate("No nodes available");
		string meta = GlimbarLocalization.Translate("Node");
		if (snapshot.CurrentDelayMs is { } delay)
			meta += $" · {delay} ms";
		else if (snapshot.DelayTesting)
			meta += " · " + GlimbarLocalization.Translate("Testing…");
		_textPaint.Color = GetMutedTextColor(142, opacity);
		DrawText(canvas, EllipsizeText(meta, _captionFont, textRight - rect.Left - pad),
			rect.Left + pad, rect.Top + 12f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = snapshot.CurrentNode.Length > 0
			? GetForegroundColor().WithAlpha((byte)(240f * opacity))
			: GetMutedTextColor(150, opacity);
		DrawText(canvas, EllipsizeText(nodeName, _bodyFont, textRight - rect.Left - pad),
			rect.Left + pad, rect.Top + 30f, SKTextAlign.Left, _bodyFont, _textPaint);

		bool canTest = !snapshot.Busy && snapshot.CurrentNode.Length > 0;
		string delayLabel = snapshot.DelayTesting
			? GlimbarLocalization.Translate("Testing…")
			: GlimbarLocalization.Translate("Test delay");
		DrawProxyButton(canvas, delayButton, delayLabel, IslandHit.ProxyDelay, 0, opacity, pointer, canTest, false);
		DrawProxyButton(canvas, listButton, GlimbarLocalization.Translate("Nodes"), IslandHit.ProxyList, 0,
			opacity, pointer, !snapshot.Busy, listOpen);
	}

	private void DrawProxyNodeList(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, int scroll,
		float opacity, SKPoint? pointer)
	{
		float radius = ScaleByPanelFactor(11f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(13f * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);
		IReadOnlyList<ProxyNodeInfo> nodes = snapshot.Nodes;
		if (nodes.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(150, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("No nodes available"), rect.MidX, rect.MidY + 4f,
				SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}

		int rowCapacity = Math.Max(1, (int)((rect.Height - 8f - (nodes.Count > 3 ? 4f : 0f)) / ProxyNodeRowHeight));
		ProxyVisibleRows = rowCapacity;
		int firstIndex = Math.Clamp(scroll, 0, Math.Max(0, nodes.Count - rowCapacity));
		int visibleCount = Math.Min(rowCapacity, nodes.Count - firstIndex);
		float rowsTop = rect.Top + 4f;
		bool hasScrollbar = nodes.Count > rowCapacity;
		float rowRight = hasScrollbar ? rect.Right - 11f : rect.Right - 5f;
		for (int row = 0; row < visibleCount; row++)
		{
			int nodeIndex = firstIndex + row;
			ProxyNodeInfo node = nodes[nodeIndex];
			SKRect rowRect = SKRect.Create(rect.Left + 5f, rowsTop + row * ProxyNodeRowHeight,
				rowRight - rect.Left - 5f, ProxyNodeRowHeight - 2f);
			float hover = !snapshot.Busy ? GetHitAlpha(IslandHit.ProxyNode, IsPointInRect(pointer, rowRect), nodeIndex) : 0f;
			if (node.IsCurrent)
			{
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)((38f + 10f * hover) * opacity));
				DrawRoundRect(canvas, rowRect, ScaleByPanelFactor(7f), _fillPaint);
			}
			else if (hover > 0.01f)
			{
				_fillPaint.Color = GetContrastColor().WithAlpha((byte)(22f * hover * opacity));
				DrawRoundRect(canvas, rowRect, ScaleByPanelFactor(7f), _fillPaint);
			}

			string delayText = node.DelayMs is { } delay ? $"{delay} ms" : "—";
			float delayWidth = MeasureTextWidth(_monoCaptionFont, "9999 ms") + 2f;
			float nameWidth = MathF.Max(20f, rowRect.Width - delayWidth - 18f);
			_textPaint.Color = node.IsCurrent
				? GetForegroundColor().WithAlpha((byte)(255f * opacity))
				: GetForegroundColor().WithAlpha((byte)(220f * opacity));
			DrawText(canvas, EllipsizeText(node.Name, _captionFont, nameWidth),
				rowRect.Left + 8f, rowRect.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetProxyDelayColor(node.DelayMs, opacity);
			DrawText(canvas, delayText, rowRect.Right - 7f, rowRect.MidY + 4f,
				SKTextAlign.Right, _monoCaptionFont, _textPaint);
			if (!snapshot.Busy)
				RegisterHit(IslandHit.ProxyNode, rowRect, nodeIndex);
		}

		if (hasScrollbar)
		{
			SKRect track = SKRect.Create(rect.Right - 6f, rect.Top + 6f, 2.5f, rect.Height - 12f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(24f * opacity));
			DrawRoundRect(canvas, track, 1.25f, _fillPaint);
			float thumbHeight = MathF.Max(14f, track.Height * rowCapacity / nodes.Count);
			float scrollProgress = nodes.Count > rowCapacity ? (float)firstIndex / (nodes.Count - rowCapacity) : 0f;
			float thumbTop = track.Top + (track.Height - thumbHeight) * scrollProgress;
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(120f * opacity));
			DrawRoundRect(canvas, SKRect.Create(track.Left, thumbTop, track.Width, thumbHeight), 1.25f, _fillPaint);
		}
	}

	private void DrawProxyTraffic(SKCanvas canvas, SKRect rect, ProxySnapshot snapshot, float opacity)
	{
		float radius = ScaleByPanelFactor(11f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(13f * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);

		string download = GlimbarLocalization.Translate("Download") + "  " +
			TransferRateFormatter.FormatRate(snapshot.DownloadBytesPerSecond, NetworkInBits);
		string upload = GlimbarLocalization.Translate("Upload") + "  " +
			TransferRateFormatter.FormatRate(snapshot.UploadBytesPerSecond, NetworkInBits);
		float halfWidth = rect.Width / 2f;
		_fillPaint.Color = _successGreen.WithAlpha((byte)(230f * opacity));
		canvas.DrawCircle(rect.Left + 12f, rect.Top + 13f, 3f, _fillPaint);
		_fillPaint.Color = _connectivityBlue.WithAlpha((byte)(230f * opacity));
		canvas.DrawCircle(rect.MidX + 8f, rect.Top + 13f, 3f, _fillPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(222f * opacity));
		DrawText(canvas, EllipsizeText(download, _captionFont, halfWidth - 28f),
			rect.Left + 20f, rect.Top + 17f, SKTextAlign.Left, _captionFont, _textPaint);
		DrawText(canvas, EllipsizeText(upload, _captionFont, halfWidth - 28f),
			rect.MidX + 16f, rect.Top + 17f, SKTextAlign.Left, _captionFont, _textPaint);

		SKRect plot = new(rect.Left + 8f, rect.Top + 25f, rect.Right - 8f, rect.Bottom - 8f);
		_hairlineStrokePaint.StrokeWidth = 1f;
		for (int guide = 1; guide <= 2; guide++)
		{
			float guideY = plot.Top + plot.Height * guide / 3f;
			_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
			canvas.DrawLine(plot.Left, guideY, plot.Right, guideY, _hairlineStrokePaint);
		}
		float maxRate = 1f;
		foreach (float value in snapshot.DownloadSamples)
			maxRate = MathF.Max(maxRate, value);
		foreach (float value in snapshot.UploadSamples)
			maxRate = MathF.Max(maxRate, value);
		DrawProxySeries(canvas, plot, snapshot.DownloadSamples, maxRate, _successGreen, opacity);
		DrawProxySeries(canvas, plot, snapshot.UploadSamples, maxRate, _connectivityBlue, opacity);

		string actionMessage = snapshot.ActionState switch
		{
			ProxyActionState.DelayTimedOut => GlimbarLocalization.Translate("Delay test timed out"),
			ProxyActionState.Unauthorized => GlimbarLocalization.Translate("Controller secret rejected"),
			ProxyActionState.Failed => GlimbarLocalization.Translate("Couldn't apply change"),
			_ => ""
		};
		if (actionMessage.Length > 0)
		{
			float textWidth = MeasureTextWidth(_captionFont, actionMessage);
			float pillWidth = MathF.Min(rect.Width - 16f, textWidth + 14f);
			SKRect pill = SKRect.Create(rect.Right - pillWidth - 8f, rect.Bottom - 24f, pillWidth, 18f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(205f * opacity));
			DrawRoundRect(canvas, pill, ScaleByPanelFactor(8f), _fillPaint);
			_textPaint.Color = _dangerRed.WithAlpha((byte)(245f * opacity));
			DrawText(canvas, EllipsizeText(actionMessage, _captionFont, pillWidth - 10f),
				pill.MidX, pill.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		}
	}

	private void DrawProxySeries(SKCanvas canvas, SKRect plot, IReadOnlyList<float> samples,
		float maxRate, SKColor color, float opacity)
	{
		if (samples.Count == 0)
			return;
		_hairlineStrokePaint.StrokeWidth = 1.6f;
		_hairlineStrokePaint.Color = color.WithAlpha((byte)(235f * opacity));
		if (samples.Count == 1)
		{
			float x = plot.Right;
			float y = plot.Bottom - Math.Clamp(samples[0] / maxRate, 0f, 1f) * plot.Height;
			_fillPaint.Color = color.WithAlpha((byte)(235f * opacity));
			canvas.DrawCircle(x, y, 2f, _fillPaint);
			return;
		}
		float step = plot.Width / Math.Max(1, samples.Count - 1);
		for (int index = 1; index < samples.Count; index++)
		{
			float x0 = plot.Left + step * (index - 1);
			float x1 = plot.Left + step * index;
			float y0 = plot.Bottom - Math.Clamp(samples[index - 1] / maxRate, 0f, 1f) * plot.Height;
			float y1 = plot.Bottom - Math.Clamp(samples[index] / maxRate, 0f, 1f) * plot.Height;
			canvas.DrawLine(x0, y0, x1, y1, _hairlineStrokePaint);
		}
	}

	private void DrawProxyButton(SKCanvas canvas, SKRect rect, string label, IslandHit hit, int index,
		float opacity, SKPoint? pointer, bool enabled, bool selected)
	{
		float hover = enabled ? GetHitAlpha(hit, IsPointInRect(pointer, rect), index) : 0f;
		float press = enabled ? GetHitScale(hit, IsPressedHit(hit, pointer, rect, index), index) : 0f;
		canvas.Save();
		float scale = 1f - 0.05f * press;
		canvas.Scale(scale, scale, rect.MidX, rect.MidY);
		_fillPaint.Color = selected
			? GetAccentColor().WithAlpha((byte)((48f + 14f * hover) * opacity))
			: GetContrastColor().WithAlpha((byte)((20f + 18f * hover) * opacity));
		DrawRoundRect(canvas, rect, ScaleByPanelFactor(8f), _fillPaint);
		_textPaint.Color = enabled
			? (selected ? GetForegroundColor() : GetForegroundColor().WithAlpha((byte)(228f * opacity)))
			: GetMutedTextColor(112, opacity);
		if (selected)
			_textPaint.Color = _textPaint.Color.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, EllipsizeText(label, _captionFont, rect.Width - 10f), rect.MidX, rect.MidY + 4f,
			SKTextAlign.Center, _captionFont, _textPaint);
		canvas.Restore();
		if (enabled)
			RegisterHit(hit, rect, index);
	}

	private SKColor GetProxyDelayColor(int? delayMs, float opacity)
	{
		if (delayMs is not { } delay)
			return GetMutedTextColor(136, opacity);
		SKColor color = delay < 100 ? _successGreen : delay < 200 ? _warningOrange : _dangerRed;
		return color.WithAlpha((byte)(225f * opacity));
	}

	private static string GetProxyClientName(ProxyClientKind client) => client switch
	{
		ProxyClientKind.ClashVergeRev => "Clash Verge Rev",
		ProxyClientKind.ClashParty => "Clash Party",
		ProxyClientKind.ClashNyanpasu => "Clash Nyanpasu",
		ProxyClientKind.FlClash => "FlClash",
		ProxyClientKind.Compatible => GlimbarLocalization.Translate("Clash API"),
		_ => GlimbarLocalization.Translate("Proxy")
	};

	private static string GetProxyModeName(ProxyMode mode) => mode switch
	{
		ProxyMode.Global => GlimbarLocalization.Translate("Global"),
		ProxyMode.Direct => GlimbarLocalization.Translate("Direct"),
		_ => GlimbarLocalization.Translate("Rule")
	};
}
