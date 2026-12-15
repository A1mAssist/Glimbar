using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class ChatDrawerWidget
{
	private void ClearMessageLayouts()
	{
		_messageLayouts.Clear();
		_lastMessageWidth = 0f;
	}

	private TextLayoutEngine GetTextLayout(float scale)
	{
		float fontSize = _appearance.TextSize * scale;
		if (_textLayout is { UsesCurrentFont: true } && Math.Abs(_textLayoutSize - fontSize) < 0.01f)
		{
			return _textLayout;
		}
		_textLayout?.Dispose();
		_textLayout = new TextLayoutEngine(fontSize);
		_textLayoutSize = fontSize;
		ClearMessageLayouts();
		return _textLayout;
	}

	private void DrawMessages(SKCanvas canvas, ChatDrawerFrame frame, ChatView view, TextLayoutEngine layout)
	{
		IReadOnlyList<ChatMessage> messages = view.Log.Messages;
		if (messages.Count == 0)
		{
			DrawEmptyState(canvas, frame, view, layout);
			_maxScrollOffset = 0f;
			return;
		}
		float scale = frame.Scale;
		float iconSize = layout.FontSize * 1.05f;
		float textLeft = frame.Messages.Left + iconSize + 7f * scale;
		float textWidth = frame.Messages.Right - textLeft;
		if (Math.Abs(textWidth - _lastMessageWidth) > 0.5f)
		{
			_messageLayouts.Clear();
			_lastMessageWidth = textWidth;
		}
		float gap = _messageSpacing * scale;
		ChatMessage newestMessage = messages[messages.Count - 1];
		if (_scrollOffset > 0f && _lastAnchoredMessage is not null && !ReferenceEquals(newestMessage, _lastAnchoredMessage))
		{
			int anchorIndex = messages.Count - 1;
			while (anchorIndex >= 0 && !ReferenceEquals(messages[anchorIndex], _lastAnchoredMessage))
			{
				_scrollOffset += (float)GetMessageLayout(messages[anchorIndex], layout, textWidth).Lines * layout.GetLineHeight() + gap;
				anchorIndex--;
			}
		}
		_lastAnchoredMessage = newestMessage;
		float totalHeight = 0f;
		foreach (ChatMessage message in messages)
		{
			totalHeight += (float)GetMessageLayout(message, layout, textWidth).Lines * layout.GetLineHeight() + gap;
		}
		_maxScrollOffset = Math.Max(0f, totalHeight - frame.Messages.Height);
		_scrollOffset = Math.Min(_scrollOffset, _maxScrollOffset);
		bool drawShadow = _appearance.SeeThrough;
		_textShadowPaint.StrokeWidth = Math.Max(2f, layout.FontSize * 0.2f);
		_textShadowPaint.Color = new SKColor(0, 0, 0, 200);
		float bottom = frame.Messages.Bottom + _scrollOffset;
		for (int index = messages.Count - 1; index >= 0; index--)
		{
			ChatMessage currentMessage = messages[index];
			ChatMessageLayout messageLayout = GetMessageLayout(currentMessage, layout, textWidth);
			float messageHeight = (float)messageLayout.Lines * layout.GetLineHeight();
			float top = bottom - messageHeight;
			if (top < frame.Messages.Bottom && bottom > frame.Messages.Top)
			{
				SKRect iconBounds = SKRect.Create(frame.Messages.Left, top + (layout.GetLineHeight() - iconSize) / 2f, iconSize, iconSize);
				DrawPlatformIcon(canvas, currentMessage.Platform, iconBounds);
				foreach (PlacedRun placedRun in messageLayout.Runs)
				{
					float baseline = top + (float)placedRun.Line * layout.GetLineHeight() + (layout.GetLineHeight() - layout.FontSize) / 2f + layout.Ascent * 0.92f;
					if (drawShadow)
					{
						layout.DrawRun(canvas, placedRun.Run, textLeft + placedRun.X, baseline, _textShadowPaint);
					}
					_textPaint.Color = placedRun.Color;
					layout.DrawRun(canvas, placedRun.Run, textLeft + placedRun.X, baseline, _textPaint);
				}
			}
			bottom = top - gap;
			if (bottom < frame.Messages.Top)
			{
				break;
			}
		}
	}

	private ChatMessageLayout GetMessageLayout(ChatMessage message, TextLayoutEngine layout, float width)
	{
		if (_messageLayouts.TryGetValue(message, out var cached))
		{
			return cached;
		}
		List<(string, bool, SKColor)> words = new List<(string, bool, SKColor)> { (message.Author, true, GetAuthorColor(message)) };
		if (message.Amount.Length > 0)
		{
			words.Add((message.Amount, true, _appearance.Accent));
		}
		string[] messageWords = message.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		foreach (string word in messageWords)
		{
			words.Add((word, false, _appearance.Text));
		}
		var (runs, lines) = layout.LayoutWords(words, 0f, width);
		var messageLayout = new ChatMessageLayout(runs, lines);
		if (_messageLayouts.Count > 600)
		{
			_messageLayouts.Clear();
		}
		_messageLayouts[message] = messageLayout;
		return messageLayout;
	}

	private SKColor GetAuthorColor(ChatMessage message)
	{
		SKColor authorColor = ((message.Color != 0) ? new SKColor((byte)(message.Color >> 16), (byte)(message.Color >> 8), (byte)message.Color) : _authorColors[(int)((uint)StringComparer.Ordinal.GetHashCode(message.Author) % _authorColors.Length)]);
		bool darkBackground = GetLuminance(_appearance.Background) < 0.5f || _appearance.SeeThrough;
		float luminance = GetLuminance(authorColor);
		if (darkBackground && luminance < 0.45f)
		{
			return BlendColor(authorColor, SKColors.White, 0.45f - luminance + 0.2f);
		}
		if (!darkBackground && luminance > 0.55f)
		{
			return BlendColor(authorColor, SKColors.Black, luminance - 0.55f + 0.25f);
		}
		return authorColor;
	}

	private static float GetLuminance(SKColor color)
	{
		return (0.2126f * (float)(int)color.Red + 0.7152f * (float)(int)color.Green + 0.0722f * (float)(int)color.Blue) / 255f;
	}

	private static SKColor BlendColor(SKColor from, SKColor targetColor, float amount)
	{
		amount = Math.Clamp(amount, 0f, 1f);
		return new SKColor((byte)((float)(int)from.Red + (float)(targetColor.Red - from.Red) * amount), (byte)((float)(int)from.Green + (float)(targetColor.Green - from.Green) * amount), (byte)((float)(int)from.Blue + (float)(targetColor.Blue - from.Blue) * amount));
	}

	private void DrawEmptyState(SKCanvas canvas, ChatDrawerFrame frame, ChatView view, TextLayoutEngine layout)
	{
		List<string> lines = new List<string>();
		foreach (ChatSource source in new[] { view.Twitch, view.YouTube })
		{
			if (source.Status != ChatStatus.Off)
			{
				lines.Add(TwitchChatReader.FormatSourceStatus(source));
			}
		}
		lines.Add((lines.Count == 0) ? GlimbarLocalization.Translate("Add a Twitch or YouTube channel in Settings > Extensions > Live streaming.") : GlimbarLocalization.Translate("Messages show up here as they arrive."));
		float top = frame.Messages.MidY - (float)lines.Count * layout.GetLineHeight() / 2f;
		foreach (string line in lines)
		{
			IEnumerable<(string, bool, SKColor)> words = from word in line.Split(' ')
														 select (w: word, false, _appearance.Text.WithAlpha(176));
			var (runs, lineCount) = layout.LayoutWords(words, 0f, frame.Messages.Width);
			foreach (PlacedRun placedRun in runs)
			{
				if (_appearance.SeeThrough)
				{
					layout.DrawRun(canvas, placedRun.Run, frame.Messages.Left + placedRun.X, top + (float)placedRun.Line * layout.GetLineHeight() + layout.Ascent, _textShadowPaint);
				}
				_textPaint.Color = placedRun.Color;
				layout.DrawRun(canvas, placedRun.Run, frame.Messages.Left + placedRun.X, top + (float)placedRun.Line * layout.GetLineHeight() + layout.Ascent, _textPaint);
			}
			top += (float)lineCount * layout.GetLineHeight() + 6f * frame.Scale;
		}
	}
}
