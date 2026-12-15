using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.Widgets;

internal sealed partial class ChatDrawerWidget : DesktopWidgetWindow
{
	protected override string WidgetName => GetType().Name;

	public enum ChatDrawerPart
	{
		None,
		Header,
		Close,
		Latest,
		Messages
	}

	public record struct ChatMessageLayout(List<PlacedRun> Runs, int Lines);

	public record struct ChatDrawerFrame(SKRect Card, SKRect Header, SKRect Close, SKRect Messages, SKRect Latest, float Scale);

	private readonly Func<ChatView> _getChatView;

	private ChatAppearance _appearance = ChatAppearance.Default;

	private ChatDrawerPart _hoveredPart;

	private const float _headerHeight = 36f;

	private const float _headerPadding = 12f;

	private const float _messageSpacing = 7f;

	private static readonly SKTypeface _boldTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

	private TextShaperCache _textShaper = new TextShaperCache();

	private static readonly SKColor _twitchPurple = new SKColor(145, 70, byte.MaxValue);

	private static readonly SKColor _youtubeRed = new SKColor(byte.MaxValue, 0, 51);

	private static readonly SKColor[] _authorColors = new SKColor[8]
	{
		new SKColor(byte.MaxValue, 122, 122),
		new SKColor(byte.MaxValue, 176, 92),
		new SKColor(245, 215, 110),
		new SKColor(139, 224, 139),
		new SKColor(92, 214, 201),
		new SKColor(111, 183, byte.MaxValue),
		new SKColor(169, 155, byte.MaxValue),
		new SKColor(240, 139, 217)
	};

	private static readonly SKPath _youtubeIconPath = PrepareIconPath(SKPath.ParseSvgPathData("M11.571 4.714h1.715v5.143H11.57zm4.715 0H18v5.143h-1.714zM6 0L1.714 4.286v15.428h5.143V24l4.286-4.286h3.428L22.286 12V0zm14.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714Z"));

	private static readonly SKPath _twitchIconPath = SKPath.ParseSvgPathData("M20.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714Z");

	private readonly SKPaint _buttonPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _textPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _textShadowPaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeJoin = SKStrokeJoin.Round
	};

	private readonly SKPaint _bodyPaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeCap = SKStrokeCap.Round
	};

	private TextLayoutEngine? _textLayout;

	private float _textLayoutSize;

	private readonly Dictionary<ChatMessage, ChatMessageLayout> _messageLayouts = new Dictionary<ChatMessage, ChatMessageLayout>(ReferenceEqualityComparer.Instance);

	private float _lastMessageWidth;

	private float _scrollOffset;

	private float _maxScrollOffset;

	private ChatMessage? _lastAnchoredMessage;

	private static readonly SKPaint _platformPaint = new SKPaint
	{
		IsAntialias = true
	};

	public ChatDrawerWidget(Func<ChatView> getChatView)
	{
		_getChatView = getChatView;
	}

	private string GetDrawerDisplayName()
	{
		return "Chat drawer";
	}

	protected override int Width => 340;

	protected override int Height => 460;

	protected override int MinWidth => 220;

	protected override int MinHeight => 160;

	protected override float HeaderHeight => _headerHeight;

	public void SetAppearance(ChatAppearance appearance)
	{
		UiDispatcher.Post(() =>
		{
			if (!(appearance == _appearance))
			{
				_appearance = appearance;
				ClearMessageLayouts();
				RenderNow();
			}
		});
	}

	protected override void OnOpened()
	{
		_scrollOffset = 0f;
	}

	protected override void OnClosed()
	{
		_textLayout?.Dispose();
		_textLayout = null;
		_textShaper.Dispose();
		_textShaper = new TextShaperCache();
		ClearMessageLayouts();
		_hoveredPart = ChatDrawerPart.None;
	}

	protected override void OnFrameRendered()
	{
		ClearMessageLayouts();
	}

	protected override NativeRect Arrange(NativeRect anchor, double scale, NativeRect workArea)
	{
		double width = (double)Width * scale;
		double height = (double)Height * scale;
		double left = (double)workArea.Right - width - 16.0 * scale;
		double top = Math.Max((double)workArea.Top + 16.0 * scale, (double)anchor.Bottom + 8.0 * scale);
		height = Math.Min(height, Math.Max((double)MinHeight * scale, (double)workArea.Bottom - top - 16.0 * scale));
		return CreateRect(left, top, width, height);
	}

	internal static NativeRect CreateRect(double x, double y, double width, double height)
	{
		int left = (int)Math.Round(x);
		int top = (int)Math.Round(y);
		return new NativeRect
		{
			Left = left,
			Top = top,
			Right = left + (int)Math.Round(width),
			Bottom = top + (int)Math.Round(height)
		};
	}

	protected override bool OnPointerDown(PixelPoint? point)
	{
		ChatDrawerPart part = point is { } position ? HitTestPart(position) : ChatDrawerPart.None;
		if (part == _hoveredPart)
		{
			return false;
		}
		_hoveredPart = part;
		return true;
	}

	protected override bool HandleClick(PixelPoint point)
	{
		switch (HitTestPart(point))
		{
			case ChatDrawerPart.Close:
				Close();
				return true;
			case ChatDrawerPart.Latest:
				_scrollOffset = 0f;
				RenderNow();
				return true;
			default:
				return false;
		}
	}

	protected override nint GetCursor(PixelPoint point)
	{
		ChatDrawerPart part = HitTestPart(point);
		if (part is not (ChatDrawerPart.Close or ChatDrawerPart.Latest))
		{
			return 0;
		}
		return Win32NativeApi.LoadCursor((nint)0, (nint)32649);
	}

	protected override void OnMouseWheel(PixelPoint point, int delta)
	{
		float scrollStep = (_textLayout?.GetLineHeight() ?? 18f) * 3f;
		_scrollOffset = Math.Clamp(_scrollOffset + (delta > 0 ? scrollStep : -scrollStep), 0f, _maxScrollOffset);
		RenderNow();
	}

	private ChatDrawerPart HitTestPart(PixelPoint point)
	{
		ChatDrawerFrame frame = ComputeFrame();
		SKPoint position = new SKPoint(point.X, point.Y);
		if (frame.Close.Contains(position))
		{
			return ChatDrawerPart.Close;
		}
		if (_scrollOffset > 0f && frame.Latest.Contains(position))
		{
			return ChatDrawerPart.Latest;
		}
		if (frame.Header.Contains(position))
		{
			return ChatDrawerPart.Header;
		}
		return ChatDrawerPart.Messages;
	}
}
