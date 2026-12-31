using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

/// <summary>
/// Draws the whole tour in one native DirectComposition surface, using the production
/// island and taskbar renderers plus a Skia-drawn tour card.
/// </summary>
internal sealed partial class TourStageRenderer : IDisposable
{
	internal const float IslandSurfaceWidth = 800f;
	internal const float IslandSurfaceHeight = 380f;
	internal const float TaskbarSurfaceHeight = 190f;

	private const float TaskbarBottomInset = 8f;
	private const int MaxTaskbarApps = 7;
	private const int MaxOtherTrayIcons = 4;
	private const float CardWidth = 400f;
	private const float CardPadding = 20f;
	private const float CardCornerRadius = 18f;
	private const float CardContentWidth = CardWidth - CardPadding * 2f;
	private const float TitleFontSize = 20f;
	private const float TitleLineHeight = 26f;
	private const float BodyFontSize = 13.5f;
	private const float BodyLineHeight = 21f;
	private const float CaptionFontSize = 11.5f;
	private const float ButtonFontSize = 12.5f;
	private const float ButtonHeight = 28f;
	private const float CardMargin = 24f;
	private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(15);

	private enum TourButton
	{
		None,
		Next,
		Skip
	}

	public event Action? Finished;

	private readonly OverlayWindow _window = new() { QuitOnDestroy = false };
	private readonly D3D12CompositionRenderer _composition = new()
	{
		FramePacingEnabled = true,
		SkipBusyFrames = true
	};
	private readonly AppSettings _settings;
	private readonly IReadOnlyList<TourStep> _steps;
	private readonly NativeRect _screen;
	private readonly int _widthPx;
	private readonly int _heightPx;
	private readonly float _dpiScale;
	private readonly float _widthDip;
	private readonly float _heightDip;
	private readonly ThemePalette _theme;
	private readonly SKColor _surfaceColor;
	private readonly SKColor _primaryTextColor;
	private readonly SKColor _secondaryTextColor;
	private readonly SKColor _borderColor;
	private readonly SKColor _accentFillColor;
	private readonly SKColor _onAccentTextColor;
	private readonly SKColor _hoverFillColor;
	private readonly SKColor _rowHoverColor;
	private readonly IslandRenderer _island;
	private readonly CardPanelController _panels;
	private readonly TaskbarOverlayRenderer _taskbar;
	private readonly TaskbarScene _taskbarScene;
	private readonly TaskbarArrangement _taskbarLayout;
	private readonly SKRect _barBounds;
	private readonly int _trackIndex;
	private readonly int _ownTrayIndex;
	private readonly int _ownTraySlotIndex;
	private readonly SKImage? _cover;
	private readonly List<SKImage> _ownedImages = [];
	private readonly DispatcherTimer _timer;
	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly SKPaint _textPaint = new() { IsAntialias = true };
	private readonly SKPaint _fillPaint = new() { IsAntialias = true };
	private readonly SKPaint _strokePaint = new()
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke
	};
	private readonly Dictionary<SKFontStyleWeight, SKTypeface> _baseTypefaces = new();
	private readonly Dictionary<(SKFontStyleWeight Weight, int CodePoint), SKTypeface> _fallbackTypefaces = new();
	private readonly Dictionary<(SKTypeface Typeface, float Size), SKFont> _fonts = new();

	private TourArtworkKind _kind;
	private string _titleText = "";
	private string _bodyText = "";
	private string _counterText = "";
	private string _nextLabel = "";
	private string _skipLabel = "";
	private string[] _titleLines = [];
	private string[] _bodyLines = [];
	private SKRect _nextButtonLocal;
	private SKRect _skipButtonLocal;
	private float _titleHeight;
	private float _bodyHeight;
	private float _footerTop;
	private float _cardHeight;
	private float _cardLeft;
	private float _cardTop;
	private float _gameStripWidth;
	private double _playbackSeconds = 63.0;
	private double _lastTickSeconds;
	private double _stepStartedSeconds;
	private int _stepIndex;
	private TourButton _hoveredButton;
	private TourButton _pressedButton;
	private bool _hasCardPosition;
	private bool _started;
	private bool _finished;
	private bool _disposed;
	private bool _deviceRecoveryAttempted;

	public TourStageRenderer(AppSettings settings, IReadOnlyList<TourStep> steps, TaskbarScene? liveTaskbarScene)
	{
		if (steps.Count == 0)
		{
			throw new ArgumentException("The tour needs at least one step.", nameof(steps));
		}
		MonitorInfo primary = Win32NativeApi.EnumerateMonitors().FirstOrDefault(monitor => (monitor.Flags & 1u) != 0);
		if (primary.Size == 0 || primary.Bounds.Width <= 0 || primary.Bounds.Height <= 0)
		{
			throw new InvalidOperationException("The primary monitor could not be measured.");
		}
		_settings = settings;
		_steps = steps;
		_screen = primary.Bounds;
		_widthPx = primary.Bounds.Width;
		_heightPx = primary.Bounds.Height;
		_dpiScale = MathF.Max(1f, Win32NativeApi.GetMonitorDpi(in primary, 96u) / 96f);
		_widthDip = _widthPx / _dpiScale;
		_heightDip = _heightPx / _dpiScale;

		_theme = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom);
		bool light = _theme.LightSurface;
		bool highContrast = SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		_surfaceColor = new SKColor(_theme.Pill.Red, _theme.Pill.Green, _theme.Pill.Blue, 255);
		_primaryTextColor = light ? new SKColor(28, 28, 30) : new SKColor(239, 237, 232);
		_secondaryTextColor = light
			? (highContrast ? new SKColor(46, 45, 42) : new SKColor(94, 92, 88))
			: (highContrast ? new SKColor(222, 219, 211) : new SKColor(185, 182, 174));
		_borderColor = _primaryTextColor.WithAlpha((byte)(light ? 31 : 38));
		_accentFillColor = _primaryTextColor;
		_onAccentTextColor = light ? new SKColor(239, 237, 232) : new SKColor(12, 12, 14);
		_hoverFillColor = light ? new SKColor(58, 58, 60) : new SKColor(220, 217, 210);
		_rowHoverColor = _primaryTextColor.WithAlpha((byte)(light ? 13 : 18));

		_trackIndex = Random.Shared.Next(IslandSurfaceHost.PreviewTracks.Length);
		_cover = IslandSurfaceHost.CreatePreviewCover(_trackIndex);
		if (_cover != null)
		{
			_ownedImages.Add(_cover);
		}

		IslandMetrics metrics = IslandMetrics.Default;
		_panels = new CardPanelController(metrics);
		_island = new IslandRenderer(metrics);
		IslandSurfaceHost.ApplySettingsToRenderer(_island, _panels, settings);
		_island.ReduceMotion = false;
		_panels.ReduceMotion = false;
		_panels.SetMediaSessionAvailable(true);
		_panels.ShelfEnabled = true;
		_panels.ClipboardEnabled = true;
		_panels.SnapToTargets();

		_taskbar = new TaskbarOverlayRenderer
		{
			Theme = settings.ResolveTaskbarTheme(_theme),
			IsIslandStyle = true,
			Edge = IslandSide.Bottom,
			BarLength = _widthDip
		};
		_taskbarScene = CreateTaskbarScene(liveTaskbarScene, out _ownTrayIndex);
		_taskbarLayout = _taskbar.BuildArrangement(_taskbarScene);
		_barBounds = TaskbarOverlayRenderer.GetBarBounds(_widthDip, TaskbarSurfaceHeight,
			_taskbarLayout.Width, _dpiScale, TaskbarBottomInset);
		_ownTraySlotIndex = FindOwnTraySlotIndex();

		_timer = new DispatcherTimer(DispatcherPriority.Normal)
		{
			Interval = FrameInterval
		};
		_timer.Tick += OnFrameTick;
	}

	private void ShowStep(int stepIndex)
	{
		if (_disposed || _finished)
		{
			return;
		}
		_stepIndex = stepIndex;
		TourStep step = _steps[stepIndex];
		_kind = step.Artwork;
		_stepStartedSeconds = _clock.Elapsed.TotalSeconds;
		_playbackSeconds = 63.0;
		_hoveredButton = TourButton.None;
		_pressedButton = TourButton.None;
		PrepareCard(step);
		ConfigureTarget(_kind);
		if (_kind is TourArtworkKind.CompactIsland or TourArtworkKind.TaskbarTray)
		{
			_panels.Pulse();
		}
		RenderFrame(0f, snapCard: !_hasCardPosition);
	}

	private void PrepareCard(TourStep step)
	{
		_titleText = GlimbarLocalization.Translate(step.Title);
		_bodyText = GlimbarLocalization.Translate(step.Body);
		_counterText = $"{_stepIndex + 1} / {_steps.Count}";
		_nextLabel = GlimbarLocalization.Translate(_stepIndex == _steps.Count - 1 ? "Done" : "Next");
		_skipLabel = GlimbarLocalization.Translate("Skip tour");
		_titleLines = WrapText(_titleText, TitleFontSize, SKFontStyleWeight.SemiBold, CardContentWidth);
		_bodyLines = WrapText(_bodyText, BodyFontSize, SKFontStyleWeight.Normal, CardContentWidth);
		_titleHeight = Math.Max(1, _titleLines.Length) * TitleLineHeight;
		_bodyHeight = Math.Max(1, _bodyLines.Length) * BodyLineHeight;
		_footerTop = CardPadding + _titleHeight + 8f + _bodyHeight + 16f;
		_cardHeight = _footerTop + ButtonHeight + CardPadding;

		float nextWidth = MathF.Max(58f, MeasureText(_nextLabel, ButtonFontSize, SKFontStyleWeight.SemiBold) + 36f);
		float skipWidth = MathF.Max(72f, MeasureText(_skipLabel, ButtonFontSize, SKFontStyleWeight.SemiBold) + 28f);
		float contentRight = CardWidth - CardPadding;
		_nextButtonLocal = SKRect.Create(contentRight - nextWidth, _footerTop, nextWidth, ButtonHeight);
		_skipButtonLocal = SKRect.Create(_nextButtonLocal.Left - 8f - skipWidth, _footerTop, skipWidth, ButtonHeight);
	}

	private void ConfigureTarget(TourArtworkKind kind)
	{
		switch (kind)
		{
			case TourArtworkKind.CompactIsland:
				_panels.SetOverlayActive(false);
				_panels.SetOpenRequested(false);
				_panels.SelectPanel(CardPanel.Media);
				break;
			case TourArtworkKind.ExpandedCard:
				_panels.SetOverlayActive(false);
				_panels.SelectPanel(CardPanel.Media);
				_panels.SetOpenRequested(true);
				break;
			case TourArtworkKind.Shelf:
				_panels.SetOverlayActive(false);
				_panels.SelectPanel(CardPanel.Shelf);
				_panels.SetOpenRequested(true);
				break;
			case TourArtworkKind.Clipboard:
				_panels.SetOverlayActive(false);
				_panels.SelectPanel(CardPanel.Clipboard);
				_panels.SetOpenRequested(true);
				break;
			case TourArtworkKind.Launchpad:
			case TourArtworkKind.TaskView:
				_panels.SetOverlayActive(false);
				_panels.SelectPanel(CardPanel.Media);
				_panels.SetOpenRequested(false);
				break;
			case TourArtworkKind.GameStrip:
				EnsureGameStripWidth();
				_panels.SetOverlayWidth(_gameStripWidth);
				_panels.SetOverlayActive(true);
				_panels.SetOpenRequested(false);
				break;
			case TourArtworkKind.TaskbarTray:
				_panels.SetOverlayActive(false);
				_panels.SelectPanel(CardPanel.Media);
				_panels.SetOpenRequested(true);
				break;
		}
	}

	private void OnFrameTick(object? sender, EventArgs args)
	{
		if (_disposed || _finished || !_started)
		{
			return;
		}
		double now = _clock.Elapsed.TotalSeconds;
		float delta = (float)Math.Clamp(now - _lastTickSeconds, 0.0, 0.05);
		_lastTickSeconds = now;
		_panels.AdvanceAnimations(delta);
		_playbackSeconds += delta;
		double trackLength = IslandSurfaceHost.PreviewTracks[_trackIndex].Length;
		if (_playbackSeconds >= trackLength)
		{
			_playbackSeconds = 0.0;
		}
		RenderFrame(delta, snapCard: false);
	}

	private void RenderFrame(float delta, bool snapCard)
	{
		if (_disposed || _finished)
		{
			return;
		}
		double now = _clock.Elapsed.TotalSeconds;
		UpdateCardPosition(delta, snapCard);
		try
		{
			_composition.RenderFrame(canvas => DrawScene(canvas, now));
		}
		catch (Exception exception)
		{
			if (!_deviceRecoveryAttempted && _composition.IsDeviceLost())
			{
				_deviceRecoveryAttempted = true;
				try
				{
					_composition.RecreateDevice();
					return;
				}
				catch (Exception recoveryException)
				{
					AppLogger.Log("Tour graphics recovery: " + recoveryException);
				}
			}
			AppLogger.Log("Tour frame: " + exception);
			FinishTour();
		}
	}

	private void UpdateCardPosition(float delta, bool snapCard)
	{
		SKRect target = _kind switch
		{
			TourArtworkKind.TaskbarTray => GetTrayBoundsLogical(),
			TourArtworkKind.Launchpad or TourArtworkKind.TaskView => GetFeatureSceneBounds(),
			_ => GetIslandBoundsLogical()
		};
		bool nearBottom = target.Top > _heightDip * 0.55f;
		float desiredLeft = target.MidX - CardWidth / 2f;
		float desiredTop = nearBottom
			? target.Top - _cardHeight - 22f
			: target.Bottom + 26f;
		float minLeft = CardMargin;
		float maxLeft = MathF.Max(minLeft, _widthDip - CardMargin - CardWidth);
		float minTop = CardMargin;
		float maxTop = MathF.Max(minTop, _heightDip - CardMargin - _cardHeight);
		desiredLeft = Math.Clamp(desiredLeft, minLeft, maxLeft);
		desiredTop = Math.Clamp(desiredTop, minTop, maxTop);
		if (!_hasCardPosition || snapCard)
		{
			_cardLeft = desiredLeft;
			_cardTop = desiredTop;
			_hasCardPosition = true;
			return;
		}
		float amount = delta <= 0f ? 0f : 1f - MathF.Exp(-delta * 16f);
		_cardLeft += (desiredLeft - _cardLeft) * amount;
		_cardTop += (desiredTop - _cardTop) * amount;
	}
}
