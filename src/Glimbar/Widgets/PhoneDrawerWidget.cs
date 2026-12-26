using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.Widgets;

internal sealed partial class PhoneDrawerWidget : DesktopWidgetWindow
{
	protected override string WidgetName => GetType().Name;

	public enum PhoneDrawerPart
	{
		None,
		Close,
		Done,
		Network,
		Clipboard,
		KeepOpen,
		ConfirmClose
	}

	internal enum ClickAction
	{
		None,
		AskToClose,
		Disconnect,
		KeepOpen,
		OpenNetworkSettings,
		ToggleClipboard
	}

	public record struct PhoneDrawerRow(TextLayoutEngine Text, List<PlacedRun> Runs, int Lines, bool Bullet, float GapAfter, PhoneDrawerPart Hit)
	{
		public float Height => (float)Lines * Text.GetLineHeight() + GapAfter;
	}

	private readonly record struct DrawerLayouts(TextLayoutEngine Title, TextLayoutEngine Body, TextLayoutEngine Caption);

	private const float _headerHeight = 40f;

	private const float _contentPadding = 16f;

	private const float _cornerRadius = 10f;

	private const float _rowHeight = 34f;

	private const float _cardMinHeight = 110f;

	private const int _maxShelfItems = 4;

	private bool _lightSurface;

	private SKColor _cardColor = new SKColor(11, 11, 12, 245);

	private static readonly SKColor _warningColor = new SKColor(byte.MaxValue, 176, 64);

	private readonly Func<PhoneViewSnapshot> _getSnapshot;

	private readonly Action _openNetworkSettings;

	private readonly Action _toggleClipboard;

	private readonly float _expandedIslandWidth;

	private SKColor _accentColor = new SKColor(10, 132, byte.MaxValue);

	private float _drawerCornerRadius = 22f;

	private TextLayoutEngine? _titleLayout;

	private TextLayoutEngine? _bodyLayout;

	private TextLayoutEngine? _captionLayout;

	private float _layoutScale;

	private readonly SKPaint _fillPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _textPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _strokePaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeCap = SKStrokeCap.Round
	};

	private PhoneDrawerPart _hoveredPart;

	private SKRect _closeBounds;

	private SKRect _primaryBounds;

	private SKRect _networkBounds;

	private SKRect _clipboardBounds;

	private SKRect _keepOpenBounds;

	private SKRect _confirmBounds;

	private bool _showCloseConfirm;

	private static readonly SKColor _dangerColor = new SKColor(232, 59, 48);

	private ITimer? _refreshTimer;

	private readonly TimeProvider _clock;

	private readonly long _startTime;

	private const int _idleRefreshMs = 33;

	private SKColor GetForegroundColor()
	{
		if (!_lightSurface)
		{
			return IslandRenderer.LightInk;
		}
		return new SKColor(28, 28, 30);
	}

	private SKColor GetPrimaryButtonTextColor()
	{
		if (!_lightSurface)
		{
			return IslandRenderer.DarkInk;
		}
		return IslandRenderer.LightInk;
	}

	private SKColor GetPrimaryButtonHoverColor()
	{
		if (!_lightSurface)
		{
			return new SKColor(220, 217, 210);
		}
		return new SKColor(58, 58, 60);
	}

	protected override float CornerRadius => _drawerCornerRadius;

	public PhoneDrawerWidget(Func<PhoneViewSnapshot> getSnapshot, Action openNetworkSettings, Action toggleClipboard, float expandedIslandWidth, LiquidMorphService liquidMorph, TimeProvider? clock = null)
		: base(liquidMorph)
	{
		_clock = clock ?? TimeProvider.System;
		_startTime = _clock.GetTimestamp();
		_getSnapshot = getSnapshot;
		_openNetworkSettings = openNetworkSettings;
		_toggleClipboard = toggleClipboard;
		_expandedIslandWidth = expandedIslandWidth;
	}

	private string GetDrawerDisplayName()
	{
		return "Phone drawer";
	}

	protected override int Width => 300;

	protected override int Height => 500;

	protected override int MinWidth => 250;

	protected override int MinHeight => 400;

	protected override float HeaderHeight => _headerHeight;

	public void ApplyTheme(ThemePalette theme, float scale)
	{
		UiDispatcher.Post(() =>
		{
			_accentColor = theme.Accent;
			_lightSurface = theme.LightSurface;
			_cardColor = theme.Pill.WithAlpha(Math.Max(theme.Pill.Alpha, (byte)242));
			_drawerCornerRadius = scale;
			SetGlassTheme(theme);
			RenderNow();
		});
	}

	protected override NativeRect Arrange(NativeRect anchor, double scale, NativeRect workArea)
	{
		double width = (double)Width * scale;
		double margin = 12.0 * scale;
		double centerX = (double)(anchor.Left + anchor.Right) / 2.0;
		double halfIslandWidth = (double)_expandedIslandWidth * scale / 2.0;
		double left = centerX + halfIslandWidth + margin;
		if (left + width > (double)workArea.Right - margin)
		{
			left = centerX - halfIslandWidth - margin - width;
		}
		left = Math.Clamp(left, (double)workArea.Left + margin, Math.Max((double)workArea.Left + margin, (double)workArea.Right - margin - width));
		double top = Math.Max((double)workArea.Top + margin, (double)anchor.Top + margin);
		double height = Math.Min((double)Height * scale, Math.Max((double)MinHeight * scale, (double)workArea.Bottom - top - margin));
		return DrawerGeometry.CreateRect(left, top, width, height);
	}

	protected override void OnOpened()
	{
		_showCloseConfirm = false;
	}

	private void UpdateScanTimer(bool scanning)
	{
		if (!scanning)
		{
			_refreshTimer?.Dispose();
			_refreshTimer = null;
			return;
		}
		if (_refreshTimer is null)
		{
			TimeSpan interval = TimeSpan.FromMilliseconds(_idleRefreshMs);
			_refreshTimer = _clock.CreateTimer(_ => RequestRender(), null, interval, interval);
		}
	}

	protected override void OnClosed()
	{
		UpdateScanTimer(false);
		ReleaseContent();
		_titleLayout?.Dispose();
		_bodyLayout?.Dispose();
		_captionLayout?.Dispose();
		_titleLayout = (_bodyLayout = (_captionLayout = null));
		_hoveredPart = PhoneDrawerPart.None;
		_closeBounds = (_primaryBounds = (_networkBounds = (_clipboardBounds = (_keepOpenBounds = (_confirmBounds = SKRect.Empty)))));
		_showCloseConfirm = false;
	}

	private PhoneDrawerPart HitTestPart(PixelPoint point)
	{
		SKPoint position = new SKPoint(point.X, point.Y);
		if (_showCloseConfirm && _keepOpenBounds.Contains(position))
		{
			return PhoneDrawerPart.KeepOpen;
		}
		if (_showCloseConfirm && _confirmBounds.Contains(position))
		{
			return PhoneDrawerPart.ConfirmClose;
		}
		if (_closeBounds.Contains(position))
		{
			return PhoneDrawerPart.Close;
		}
		if (!_showCloseConfirm && _primaryBounds.Contains(position))
		{
			return PhoneDrawerPart.Done;
		}
		if (_networkBounds.Contains(position))
		{
			return PhoneDrawerPart.Network;
		}
		if (_clipboardBounds.Contains(position))
		{
			return PhoneDrawerPart.Clipboard;
		}
		return PhoneDrawerPart.None;
	}

	protected override bool OnPointerDown(PixelPoint? point)
	{
		PhoneDrawerPart part = point is PixelPoint position ? HitTestPart(position) : PhoneDrawerPart.None;
		if (part == _hoveredPart)
		{
			return false;
		}
		_hoveredPart = part;
		return true;
	}

	internal static ClickAction ResolveClick(PhoneDrawerPart part, bool confirming) => part switch
	{
		PhoneDrawerPart.Close when confirming => ClickAction.Disconnect,
		PhoneDrawerPart.Close => ClickAction.AskToClose,
		PhoneDrawerPart.Done when !confirming => ClickAction.AskToClose,
		PhoneDrawerPart.ConfirmClose => ClickAction.Disconnect,
		PhoneDrawerPart.KeepOpen => ClickAction.KeepOpen,
		PhoneDrawerPart.Network => ClickAction.OpenNetworkSettings,
		PhoneDrawerPart.Clipboard => ClickAction.ToggleClipboard,
		_ => ClickAction.None
	};

	protected override bool HandleClick(PixelPoint point)
	{
		switch (ResolveClick(HitTestPart(point), _showCloseConfirm))
		{
			case ClickAction.Disconnect:
				_showCloseConfirm = false;
				Close();
				return true;
			case ClickAction.AskToClose:
				ShowCloseConfirm();
				return true;
			case ClickAction.KeepOpen:
				_showCloseConfirm = false;
				_hoveredPart = HitTestPart(point);
				RequestRender();
				return true;
			case ClickAction.OpenNetworkSettings:
				_openNetworkSettings();
				return true;
			case ClickAction.ToggleClipboard:
				_toggleClipboard();
				return true;
		}
		return false;
	}

	protected override nint GetCursor(PixelPoint point)
	{
		if (HitTestPart(point) == PhoneDrawerPart.None)
		{
			return 0;
		}
		return Win32NativeApi.LoadCursor((nint)0, (nint)32649);
	}

	public void ShowCloseConfirm()
	{
		UiDispatcher.Post(() =>
		{
			_showCloseConfirm = true;
			RenderNow();
		});
	}
}
