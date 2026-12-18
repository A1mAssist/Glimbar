using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

/// <summary>
/// Draws the whole tour in one native DirectComposition surface, using the production
/// island and taskbar renderers plus a Skia-drawn tour card.
/// </summary>
internal sealed class TourStageRenderer : IDisposable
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
			Theme = _theme,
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

	public void Start()
	{
		if (_started || _disposed)
		{
			return;
		}
		_window.Create(_screen.Left, _screen.Top, _widthPx, _heightPx, GlimbarLocalization.Translate("Glimbar tour"));
		_window.SetClickThrough(false);
		_window.EnableActivation();
		_composition.Initialize(_window.Handle, _widthPx, _heightPx);
		_window.MouseMoved += OnMouseMoved;
		_window.MouseLeft += OnMouseLeft;
		_window.LeftButtonChanged += OnLeftButtonChanged;
		_window.KeyDown += OnKeyDown;
		_window.Destroyed += OnWindowDestroyed;
		_window.ShouldShowHandCursor = ShouldShowHandCursor;
		_window.BringToTop();
		_window.ActivateForInput();
		_started = true;
		_lastTickSeconds = _clock.Elapsed.TotalSeconds;
		ShowStep(0);
		if (!_finished)
		{
			_timer.Start();
		}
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

	private void EnsureGameStripWidth()
	{
		if (_gameStripWidth > 0f)
		{
			return;
		}
		var measurePanels = new CardPanelController(IslandMetrics.Default);
		IslandSurfaceHost.ApplySettingsToRenderer(_island, measurePanels, _settings);
		measurePanels.SetMediaSessionAvailable(true);
		measurePanels.SetOverlayWidth(IslandMetrics.Default.OverlayWidth);
		measurePanels.SetOverlayActive(true);
		measurePanels.SnapToTargets();
		DateTimeOffset now = DateTimeOffset.Now;
		using (SKSurface scratch = SKSurface.Create(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul)))
		{
			_island.DrawFrame(scratch.Canvas, 1f, IslandSurfaceWidth, measurePanels, CreateMedia(now), _cover, default,
				CreateContent(TourArtworkKind.GameStrip, now), now, 0.0);
		}
		_gameStripWidth = Math.Clamp(_island.OverlayWidth, 120f, IslandSurfaceWidth - 40f);
		IslandSurfaceHost.ApplySettingsToRenderer(_island, _panels, _settings);
		_island.ReduceMotion = false;
		_panels.ReduceMotion = false;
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
		SKRect target = _kind == TourArtworkKind.TaskbarTray
			? GetTrayBoundsLogical()
			: GetIslandBoundsLogical();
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

	private void DrawScene(SKCanvas canvas, double now)
	{
		canvas.Clear(new SKColor(0, 0, 0, 184));
		DateTimeOffset timestamp = DateTimeOffset.Now;
		MediaSnapshot media = CreateMedia(timestamp);
		PanelContent content = CreateContent(_kind, timestamp);
		_island.UseCpuChroma = _composition.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
		_island.MediaLevel = 0.42f + 0.34f * MathF.Sin((float)now * 2.3f);
		_island.MusicVolume = new MusicVolume(true, 0.68f, false, double.NegativeInfinity);
		_island.MediaMeterAvailable = true;

		float islandOffsetX = _widthPx / 2f - IslandSurfaceWidth * _dpiScale / 2f;
		canvas.Save();
		canvas.Translate(islandOffsetX, 0f);
		_island.DrawFrame(canvas, _dpiScale, IslandSurfaceWidth, _panels, media, _cover, default,
			content, timestamp, now + 5.0);
		canvas.Restore();
		DrawIslandHighlight(canvas, now, islandOffsetX);

		if (_kind == TourArtworkKind.TaskbarTray)
		{
			DrawTaskbar(canvas, now);
		}

		canvas.Save();
		canvas.Translate(_cardLeft * _dpiScale, _cardTop * _dpiScale);
		canvas.Scale(_dpiScale);
		DrawCard(canvas);
		canvas.Restore();
	}

	private void DrawIslandHighlight(SKCanvas canvas, double now, float islandOffsetX)
	{
		SKRect bounds = _island.GetIslandBounds(_panels, IslandSurfaceWidth);
		bounds.Offset(islandOffsetX / _dpiScale, 0f);
		float radius = MathF.Min(_panels.CornerRadius * _island.OpenScale, MathF.Min(bounds.Width, bounds.Height) / 2f);
		DrawHighlight(canvas, bounds, radius, 6f, HighlightPulse(now));
	}

	private void DrawTaskbar(SKCanvas canvas, double now)
	{
		_taskbar.UseCpuChroma = _composition.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
		TaskbarScene frameScene = _taskbarScene with { Now = DateTime.Now };
		bool hover = now - _stepStartedSeconds >= 0.3;
		var pointer = hover && _ownTraySlotIndex >= 0
			? new TaskbarPointer(_ownTraySlotIndex, -1, null, 0f)
			: TaskbarPointer.None;
		canvas.Save();
		canvas.Translate(0f, (_heightDip - TaskbarSurfaceHeight) * _dpiScale);
		_taskbar.DrawTaskbar(canvas, _dpiScale, _widthDip, TaskbarSurfaceHeight, frameScene,
			_taskbarLayout, _taskbarLayout.Width, pointer, clear: false);
		canvas.Restore();
		SKRect tray = GetTraySlotLogicalBounds();
		tray.Offset(0f, _heightDip - TaskbarSurfaceHeight);
		DrawHighlight(canvas, tray, 9f, 4f, HighlightPulse(now));
	}

	private static float HighlightPulse(double now) => 0.82f + 0.18f * MathF.Sin((float)now * 3.1f);

	private void DrawHighlight(SKCanvas canvas, SKRect bounds, float radius, float inflate, float pulse)
	{
		SKRect outline = SKRect.Inflate(bounds, inflate, inflate);
		outline.Left = MathF.Max(4f, outline.Left);
		outline.Top = MathF.Max(4f, outline.Top);
		outline.Right = MathF.Min(_widthDip - 4f, outline.Right);
		outline.Bottom = MathF.Min(_heightDip - 4f, outline.Bottom);
		float outlineRadius = MathF.Min(radius + inflate, MathF.Min(outline.Width, outline.Height) / 2f);

		canvas.Save();
		canvas.Scale(_dpiScale);
		_fillPaint.Style = SKPaintStyle.Stroke;
		_fillPaint.StrokeWidth = 10f;
		_fillPaint.Color = _theme.Accent.WithAlpha((byte)(32f * pulse));
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 4.5f;
		_fillPaint.Color = _theme.Accent.WithAlpha((byte)(98f * pulse));
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 2.4f;
		_fillPaint.Color = _theme.Accent.WithAlpha(248);
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 0.8f;
		_fillPaint.Color = new SKColor(255, 255, 255, 108);
		SKRect innerRect = SKRect.Inflate(outline, -1.2f, -1.2f);
		float innerRadius = MathF.Max(1f, outlineRadius - 1.2f);
		canvas.DrawRoundRect(innerRect, innerRadius, innerRadius, _fillPaint);
		canvas.Restore();
		_fillPaint.Style = SKPaintStyle.Fill;
	}

	private SKRect GetTraySlotLogicalBounds()
	{
		float slotOrigin = TaskbarOverlayRenderer.GetSlotOriginX(_widthDip, _taskbarLayout, _dpiScale);
		foreach (PlacedSlot placed in _taskbarLayout.Slots)
		{
			if (placed.Slot.Kind == TaskbarSlotKind.Tray && placed.Slot.Index == _ownTrayIndex)
			{
				return SKRect.Create(slotOrigin + placed.X, _barBounds.Top, placed.Slot.Width, _barBounds.Height);
			}
		}
		return SKRect.Create(_widthDip / 2f - 20f, _barBounds.Top, 40f, _barBounds.Height);
	}

	private SKRect GetIslandBoundsLogical()
	{
		SKRect bounds = _island.GetIslandBounds(_panels, IslandSurfaceWidth);
		bounds.Offset(_widthDip / 2f - IslandSurfaceWidth / 2f, 0f);
		return bounds;
	}

	private SKRect GetTrayBoundsLogical()
	{
		SKRect bounds = GetTraySlotLogicalBounds();
		bounds.Offset(0f, _heightDip - TaskbarSurfaceHeight);
		return bounds;
	}

	private int FindOwnTraySlotIndex()
	{
		for (int index = 0; index < _taskbarLayout.Slots.Count; index++)
		{
			PlacedSlot placed = _taskbarLayout.Slots[index];
			if (placed.Slot.Kind == TaskbarSlotKind.Tray && placed.Slot.Index == _ownTrayIndex)
			{
				return index;
			}
		}
		return -1;
	}

	private void DrawCard(SKCanvas canvas)
	{
		SKRect card = SKRect.Create(0f, 0f, CardWidth, _cardHeight);
		_fillPaint.Style = SKPaintStyle.Fill;
		_fillPaint.Color = _surfaceColor;
		canvas.DrawRoundRect(card, CardCornerRadius, CardCornerRadius, _fillPaint);
		_strokePaint.StrokeWidth = 1f;
		_strokePaint.Color = _borderColor;
		SKRect borderRect = SKRect.Inflate(card, -0.5f, -0.5f);
		canvas.DrawRoundRect(borderRect, CardCornerRadius - 0.5f, CardCornerRadius - 0.5f, _strokePaint);

		float top = CardPadding;
		foreach (string line in _titleLines)
		{
			float baseline = BaselineForTop(top, TitleLineHeight, TitleFontSize, SKFontStyleWeight.SemiBold);
			DrawText(canvas, line, CardPadding, baseline, TitleFontSize, SKFontStyleWeight.SemiBold, _primaryTextColor);
			top += TitleLineHeight;
		}
		top += 8f;
		foreach (string line in _bodyLines)
		{
			float baseline = BaselineForTop(top, BodyLineHeight, BodyFontSize, SKFontStyleWeight.Normal);
			DrawText(canvas, line, CardPadding, baseline, BodyFontSize, SKFontStyleWeight.Normal, _secondaryTextColor);
			top += BodyLineHeight;
		}

		float captionBaseline = BaselineForTop(_footerTop, ButtonHeight, CaptionFontSize, SKFontStyleWeight.Normal);
		DrawText(canvas, _counterText, CardPadding, captionBaseline, CaptionFontSize, SKFontStyleWeight.Normal, _secondaryTextColor);
		DrawButton(canvas, _skipButtonLocal, _skipLabel, primary: false, _hoveredButton == TourButton.Skip);
		DrawButton(canvas, _nextButtonLocal, _nextLabel, primary: true, _hoveredButton == TourButton.Next);
	}

	private void DrawButton(SKCanvas canvas, SKRect bounds, string label, bool primary, bool hovered)
	{
		float radius = bounds.Height / 2f;
		_fillPaint.Style = SKPaintStyle.Fill;
		if (primary)
		{
			_fillPaint.Color = hovered ? _hoverFillColor : _accentFillColor;
			canvas.DrawRoundRect(bounds, radius, radius, _fillPaint);
		}
		else
		{
			if (hovered)
			{
				_fillPaint.Color = _rowHoverColor;
				canvas.DrawRoundRect(bounds, radius, radius, _fillPaint);
			}
			_strokePaint.StrokeWidth = 1f;
			_strokePaint.Color = _borderColor;
			canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f, radius - 0.5f, _strokePaint);
		}
		float width = MeasureText(label, ButtonFontSize, SKFontStyleWeight.SemiBold);
		SKFont font = GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), ButtonFontSize);
		float baseline = bounds.MidY - (font.Metrics.Ascent + font.Metrics.Descent) / 2f;
		SKColor textColor = primary ? _onAccentTextColor : _primaryTextColor;
		DrawText(canvas, label, bounds.MidX - width / 2f, baseline, ButtonFontSize, SKFontStyleWeight.SemiBold, textColor);
	}

	private SKTypeface BaseTypeface(SKFontStyleWeight weight)
	{
		if (_baseTypefaces.TryGetValue(weight, out SKTypeface? cached))
		{
			return cached;
		}
		SKTypeface typeface = FontCatalog.GetSelectedTypeface(weight)
			?? SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
			?? SKTypeface.Default;
		_baseTypefaces[weight] = typeface;
		return typeface;
	}

	private SKFont GetFont(SKTypeface typeface, float size)
	{
		var key = (typeface, size);
		if (_fonts.TryGetValue(key, out SKFont? cached))
		{
			return cached;
		}
		var font = new SKFont(typeface, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.Antialias,
			Hinting = FontCatalog.GetHintingMode(typeface)
		};
		_fonts[key] = font;
		return font;
	}

	private SKTypeface ResolveTypeface(SKFontStyleWeight weight, int codePoint)
	{
		SKTypeface baseTypeface = BaseTypeface(weight);
		if (GetFont(baseTypeface, 14f).ContainsGlyph(codePoint))
		{
			return baseTypeface;
		}
		var key = (weight, codePoint);
		if (_fallbackTypefaces.TryGetValue(key, out SKTypeface? cached))
		{
			return cached;
		}
		SKTypeface fallback = FontCatalog.MatchFallbackTypeface("Segoe UI", weight, codePoint)
			?? SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
			?? baseTypeface;
		_fallbackTypefaces[key] = fallback;
		return fallback;
	}

	private static int FirstCodePoint(string element) =>
		element.Length >= 2 && char.IsHighSurrogate(element[0]) && char.IsLowSurrogate(element[1])
			? char.ConvertToUtf32(element, 0)
			: element[0];

	private static bool IsWideCodePoint(int codePoint) => codePoint is
		>= 0x2E80 and <= 0x9FFF or
		>= 0xF900 and <= 0xFAFF or
		>= 0xFF00 and <= 0xFFEF or
		>= 0x20000 and <= 0x323AF;

	private float MeasureText(string text, float size, SKFontStyleWeight weight)
	{
		float width = 0f;
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string element = text.Substring(index, length);
			SKTypeface typeface = ResolveTypeface(weight, FirstCodePoint(element));
			width += GetFont(typeface, size).MeasureText(element);
			index += length;
		}
		return width;
	}

	private void DrawText(SKCanvas canvas, string text, float x, float baseline, float size, SKFontStyleWeight weight, SKColor color)
	{
		_textPaint.Color = color;
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string first = text.Substring(index, length);
			SKTypeface typeface = ResolveTypeface(weight, FirstCodePoint(first));
			StringBuilder run = new(first);
			int next = index + length;
			while (next < text.Length)
			{
				int nextLength = StringInfo.GetNextTextElementLength(text.AsSpan(next));
				string element = text.Substring(next, nextLength);
				SKTypeface nextTypeface = ResolveTypeface(weight, FirstCodePoint(element));
				if (!ReferenceEquals(typeface, nextTypeface))
				{
					break;
				}
				run.Append(element);
				next += nextLength;
			}
			string runText = run.ToString();
			SKFont font = GetFont(typeface, size);
			canvas.DrawText(runText, x, baseline, SKTextAlign.Left, font, _textPaint);
			x += font.MeasureText(runText);
			index = next;
		}
	}

	private float BaselineForTop(float top, float lineHeight, float size, SKFontStyleWeight weight)
	{
		SKFont font = GetFont(BaseTypeface(weight), size);
		float textHeight = font.Metrics.Descent - font.Metrics.Ascent;
		return top + (lineHeight - textHeight) / 2f - font.Metrics.Ascent;
	}

	private string[] WrapText(string text, float size, SKFontStyleWeight weight, float maxWidth)
	{
		var tokens = new List<string>();
		var word = new StringBuilder();
		int index = 0;
		while (index < text.Length)
		{
			int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
			string element = text.Substring(index, length);
			int codePoint = FirstCodePoint(element);
			bool whitespace = element.Length == 1 && char.IsWhiteSpace(element[0]);
			if (whitespace || IsWideCodePoint(codePoint))
			{
				if (word.Length > 0)
				{
					tokens.Add(word.ToString());
					word.Clear();
				}
				tokens.Add(element);
			}
			else
			{
				word.Append(element);
			}
			index += length;
		}
		if (word.Length > 0)
		{
			tokens.Add(word.ToString());
		}

		var lines = new List<string>();
		var line = new StringBuilder();
		foreach (string token in tokens)
		{
			bool whitespace = token.Length == 1 && char.IsWhiteSpace(token[0]);
			if (whitespace)
			{
				if (line.Length > 0 && MeasureText(line.ToString() + token, size, weight) <= maxWidth)
				{
					line.Append(token);
				}
				continue;
			}
			string candidate = line.ToString() + token;
			if (line.Length == 0 || MeasureText(candidate, size, weight) <= maxWidth)
			{
				line.Append(token);
				continue;
			}
			lines.Add(line.ToString().TrimEnd());
			line.Clear();
			if (MeasureText(token, size, weight) <= maxWidth)
			{
				line.Append(token);
				continue;
			}
			int tokenIndex = 0;
			while (tokenIndex < token.Length)
			{
				int elementLength = StringInfo.GetNextTextElementLength(token.AsSpan(tokenIndex));
				string element = token.Substring(tokenIndex, elementLength);
				if (line.Length > 0 && MeasureText(line.ToString() + element, size, weight) > maxWidth)
				{
					lines.Add(line.ToString().TrimEnd());
					line.Clear();
				}
				line.Append(element);
				tokenIndex += elementLength;
			}
		}
		if (line.Length > 0)
		{
			lines.Add(line.ToString().TrimEnd());
		}
		return lines.Count > 0 ? lines.ToArray() : [""];
	}

	private void OnMouseMoved()
	{
		_hoveredButton = HitTestButton(_window.MousePosition.X / _dpiScale, _window.MousePosition.Y / _dpiScale);
	}

	private void OnMouseLeft()
	{
		_hoveredButton = TourButton.None;
	}

	private void OnLeftButtonChanged(bool down)
	{
		if (_finished || _disposed)
		{
			return;
		}
		float x = _window.MousePosition.X / _dpiScale;
		float y = _window.MousePosition.Y / _dpiScale;
		TourButton hit = HitTestButton(x, y);
		if (down)
		{
			_pressedButton = hit;
			return;
		}
		TourButton pressed = _pressedButton;
		_pressedButton = TourButton.None;
		if (hit == TourButton.None || hit != pressed)
		{
			return;
		}
		if (hit == TourButton.Skip)
		{
			FinishTour();
		}
		else
		{
			AdvanceTour();
		}
	}

	private bool ShouldShowHandCursor(int pixelX, int pixelY) =>
		HitTestButton(pixelX / _dpiScale, pixelY / _dpiScale) != TourButton.None;

	private TourButton HitTestButton(float x, float y)
	{
		SKRect next = SKRect.Create(_cardLeft + _nextButtonLocal.Left, _cardTop + _nextButtonLocal.Top,
			_nextButtonLocal.Width, _nextButtonLocal.Height);
		if (next.Contains(x, y))
		{
			return TourButton.Next;
		}
		SKRect skip = SKRect.Create(_cardLeft + _skipButtonLocal.Left, _cardTop + _skipButtonLocal.Top,
			_skipButtonLocal.Width, _skipButtonLocal.Height);
		return skip.Contains(x, y) ? TourButton.Skip : TourButton.None;
	}

	private void OnKeyDown(int virtualKey, bool isRepeat)
	{
		if (_finished || _disposed || isRepeat)
		{
			return;
		}
		if (virtualKey == 0x1B)
		{
			FinishTour();
			return;
		}
		if (virtualKey is 0x0D or 0x20 or 0x27)
		{
			AdvanceTour();
		}
	}

	private void AdvanceTour()
	{
		if (_finished || _disposed)
		{
			return;
		}
		if (_stepIndex + 1 < _steps.Count)
		{
			ShowStep(_stepIndex + 1);
		}
		else
		{
			FinishTour();
		}
	}

	private void FinishTour()
	{
		if (_finished)
		{
			return;
		}
		_finished = true;
		_timer.Stop();
		Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
		Action? finished = Finished;
		dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
		{
			Dispose();
			finished?.Invoke();
		}));
	}

	private void OnWindowDestroyed()
	{
		if (!_disposed && !_finished)
		{
			FinishTour();
		}
	}

	private MediaSnapshot CreateMedia(DateTimeOffset now)
	{
		IslandSurfaceHost.Song track = IslandSurfaceHost.PreviewTracks[_trackIndex];
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(_playbackSeconds), TimeSpan.FromSeconds(track.Length), now, true);
		return new MediaSnapshot(true, true, track.Title, track.Artist, "Glimbar.Preview", timeline,
			canSeek: true, canSkipNext: true, canSkipPrevious: true, artworkVersion: _trackIndex + 1, album: track.Album);
	}

	private PanelContent CreateContent(TourArtworkKind kind, DateTimeOffset now)
	{
		var content = PanelContent.Empty with
		{
			Shelf = CreateShelfItems(),
			ShelfTabAvailable = true,
			PhoneTabAvailable = true,
			Clipboard = CreateClipboardEntries(now),
			ClipboardFilter = ClipFilter.All
		};
		return kind switch
		{
			TourArtworkKind.GameStrip => content with
			{
				OverlayItems = OverlayItem.Fps | OverlayItem.Cpu | OverlayItem.Gpu | OverlayItem.Ram,
				Stats = CreateLiveStats(),
				Fps = CreateLiveFps()
			},
			_ => content
		};
	}

	private StatsSnapshot CreateLiveStats()
	{
		float t = (float)_clock.Elapsed.TotalSeconds;
		float slow = MathF.Sin(t * 1.35f);
		float medium = MathF.Sin(t * 2.15f + 0.8f);
		return new StatsSnapshot(
			21f + 2.6f * slow,
			15f + 1.9f * medium,
			47f + 0.6f * slow,
			12_000_000d * (1.0 + 0.14 * medium),
			1_500_000d * (1.0 + 0.18 * slow),
			15.2d,
			32.0d);
	}

	private float CreateLiveFps() => 144f + MathF.Round(MathF.Sin((float)_clock.Elapsed.TotalSeconds * 1.9f) * 1.7f);

	private static IReadOnlyList<ShelfItem> CreateShelfItems() =>
	[
		new ShelfItem(Path.Combine("Glimbar tour", "Launch film.mp4"), "Launch film.mp4", "mp4", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Invoice-October.pdf"), "Invoice-October.pdf", "pdf", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Brand kit.zip"), "Brand kit.zip", "zip", false),
		new ShelfItem(Path.Combine("Glimbar tour", "Night drive.mp3"), "Night drive.mp3", "mp3", false)
	];

	private static IReadOnlyList<ClipboardEntry> CreateClipboardEntries(DateTimeOffset now) =>
	[
		new ClipboardEntry("https://github.com/A1mAssist/Glimbar", "https://github.com/A1mAssist/Glimbar", now.AddMinutes(-2), pinned: true),
		new ClipboardEntry("Design review tomorrow at 10:30", "Design review tomorrow at 10:30", now.AddMinutes(-8)),
		new ClipboardEntry("git switch -c island-tour", "git switch -c island-tour", now.AddMinutes(-14)),
		new ClipboardEntry("The build is green. Ship it after lunch.", "The build is green. Ship it after lunch.", now.AddHours(-1))
	];

	private TaskbarScene CreateTaskbarScene(TaskbarScene? live, out int ownTrayIndex)
	{
		var apps = new List<TaskbarApp>();
		var appIcons = new Dictionary<string, SKImage>(StringComparer.OrdinalIgnoreCase);
		IReadOnlyList<TaskbarApp> liveApps = live?.Apps ?? Array.Empty<TaskbarApp>();
		if (liveApps.Count > 0)
		{
			foreach (TaskbarApp app in liveApps.Where(app => app.IsActive).Concat(liveApps.Where(app => !app.IsActive)))
			{
				if (apps.Count >= MaxTaskbarApps || apps.Any(existing => existing.AppKey == app.AppKey))
				{
					continue;
				}
				apps.Add(app);
			}
			if (live?.AppIcons != null)
			{
				foreach (var pair in live.AppIcons)
				{
					appIcons[pair.Key] = pair.Value;
				}
			}
		}

		IReadOnlyList<TaskbarPin> pins = _settings.TaskbarPins ?? TaskbarPinStore.ReadPins();
		var (pinnedApps, _) = TaskbarPinStore.BuildPinnedApps(pins);
		if (apps.Count == 0)
		{
			foreach (PinnedApp pin in pinnedApps)
			{
				if (apps.Count >= MaxTaskbarApps || string.IsNullOrEmpty(pin.AppKey))
				{
					continue;
				}
				apps.Add(new TaskbarApp(pin.AppKey, pin.Name, pin.LaunchPath, Array.Empty<TaskWindow>(), true));
			}
		}
		foreach (PinnedApp pin in pinnedApps)
		{
			if (appIcons.ContainsKey(pin.AppKey))
			{
				continue;
			}
			SKImage? icon = LoadAppIcon(pin.LaunchPath);
			if (icon != null)
			{
				appIcons[pin.AppKey] = icon;
				_ownedImages.Add(icon);
			}
		}
		foreach (TaskbarApp app in apps)
		{
			if (appIcons.ContainsKey(app.AppKey))
			{
				continue;
			}
			SKImage? icon = LoadAppIcon(app.LaunchPath);
			if (icon != null)
			{
				appIcons[app.AppKey] = icon;
				_ownedImages.Add(icon);
			}
		}

		SKImage? ownIcon = LoadGlimbarIcon();
		TrayIconState ownTray = new("glimbar-tour", "Glimbar", ownIcon, true, Environment.ProcessId)
		{
			PreferenceKey = "glimbar-tour"
		};
		var tray = new List<TrayIconState>();
		int otherCount = 0;
		foreach (TrayIconState icon in live?.Tray ?? Array.Empty<TrayIconState>())
		{
			bool isOwn = IsGlimbarTrayIcon(icon);
			if (isOwn)
			{
				if (!tray.Any(IsGlimbarTrayIcon))
				{
					ownTray = new TrayIconState(icon.Id, string.IsNullOrWhiteSpace(icon.Title) ? "Glimbar" : icon.Title,
						icon.Icon ?? ownIcon, true, Environment.ProcessId)
					{
						PreferenceKey = icon.PreferenceKey
					};
					tray.Add(ownTray);
				}
			}
			else if (otherCount < MaxOtherTrayIcons && icon.Icon != null)
			{
				tray.Add(new TrayIconState(icon.Id, icon.Title, icon.Icon, true, icon.ProcessId)
				{
					PreferenceKey = icon.PreferenceKey
				});
				otherCount++;
			}
		}
		if (!tray.Any(IsGlimbarTrayIcon))
		{
			tray.Insert(Math.Min(tray.Count, 2), ownTray);
		}
		ownTrayIndex = tray.FindIndex(IsGlimbarTrayIcon);

		QuickStatus quick = live?.Quick ?? new QuickStatus(
			new NetworkSnapshot(NetworkKind.Wifi, 3), 0.68f, false, false, 0, false);
		var extras = new TaskbarExtras(true, true, _cover, live?.Extras.Timer);
		return new TaskbarScene(apps, appIcons, tray, quick, extras, DateTime.Now, _ => false,
			live?.BadgeOf, live?.LargeIcons, live?.AppBadgeOf, live?.Input, quiet: false)
		{
			ShowClockSeconds = _settings.TaskbarClockSeconds
		};
	}

	private static SKImage? LoadAppIcon(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		string source = path;
		if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				string target = ShortcutResolver.ResolveShortcut(path).Target;
				if (!string.IsNullOrWhiteSpace(target))
				{
					source = target;
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
			{
				AppLogger.Log("Tour icon target: " + exception.Message);
			}
		}
		return ShellIconExtractor.GetShellIcon(source, 32);
	}

	private static bool IsGlimbarTrayIcon(TrayIconState icon) =>
		icon.ProcessId == Environment.ProcessId ||
		icon.Id.Contains("glimbar", StringComparison.OrdinalIgnoreCase) ||
		icon.Title.Contains("Glimbar", StringComparison.OrdinalIgnoreCase);

	private SKImage? LoadGlimbarIcon()
	{
		SKImage? image = null;
		string? processPath = Environment.ProcessPath;
		if (!string.IsNullOrEmpty(processPath))
		{
			image = ShellIconExtractor.GetShellIcon(processPath, 32);
		}
		if (image == null)
		{
			using Stream? stream = typeof(TourStageRenderer).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
			if (stream != null)
			{
				using SKData data = SKData.Create(stream);
				image = SKImage.FromEncodedData(data);
			}
		}
		if (image != null)
		{
			_ownedImages.Add(image);
		}
		return image;
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_timer.Stop();
		_timer.Tick -= OnFrameTick;
		_window.MouseMoved -= OnMouseMoved;
		_window.MouseLeft -= OnMouseLeft;
		_window.LeftButtonChanged -= OnLeftButtonChanged;
		_window.KeyDown -= OnKeyDown;
		_window.Destroyed -= OnWindowDestroyed;
		_window.ShouldShowHandCursor = null;
		_composition.Dispose();
		_window.Dispose();
		_taskbar.Dispose();
		_island.Dispose();
		foreach (SKImage image in _ownedImages)
		{
			image.Dispose();
		}
		_ownedImages.Clear();
		foreach (SKFont font in _fonts.Values)
		{
			font.Dispose();
		}
		_fonts.Clear();
		_textPaint.Dispose();
		_fillPaint.Dispose();
		_strokePaint.Dispose();
		Finished = null;
	}
}
