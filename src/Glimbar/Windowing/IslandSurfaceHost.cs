using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class IslandSurfaceHost : Border
{
	public enum IslandSurfaceMode
	{
		Resting,
		Open
	}

	public sealed record Song
	{
		public string Title { get; set; }

		public string Artist { get; set; }

		public string Album { get; set; }

		public double Length { get; set; }

		public string CoverResource { get; set; }

		public Song(string title, string artist, string album, double length, string coverResource)
		{
			Title = title;
			Artist = artist;
			Album = album;
			Length = length;
			CoverResource = coverResource;
		}

		public void Deconstruct(out string title, out string artist, out string album, out double length)
		{
			title = Title;
			artist = Artist;
			album = Album;
			length = Length;
		}
	}

	public enum RenderPacing
	{
		None,
		Slow,
		EveryFrame
	}

	public sealed class SurfaceModeToggle : Border
	{
		private readonly Border _restingButton;
		private readonly Border _openButton;
		private readonly Action<bool> _onModeChanged;

		public SurfaceModeToggle(string restingText, string openText, Action<bool> onModeChanged)
		{
			_onModeChanged = onModeChanged;
			CornerRadius = new CornerRadius(12);
			Background = new SolidColorBrush(Color.FromArgb(153, 12, 12, 14));
			_restingButton = CreateButton(restingText);
			_openButton = CreateButton(openText);
			Child = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Children = { _restingButton, _openButton }
			};
			SetOpen(true);
		}

		public void SetOpen(bool isOpen)
		{
			ApplySelection(_restingButton, !isOpen);
			ApplySelection(_openButton, isOpen);
		}

		private static void ApplySelection(Border button, bool selected)
		{
			button.Background = selected ? new SolidColorBrush(Color.FromRgb(239, 237, 232)) : Brushes.Transparent;
			((TextBlock)button.Child).Foreground = new SolidColorBrush(selected
				? Color.FromRgb(12, 12, 14) : Color.FromArgb(192, 239, 237, 232));
		}

		private Border CreateButton(string text)
		{
			var button = new Border
			{
				CornerRadius = new CornerRadius(10),
				Padding = new Thickness(10, 3, 10, 4),
				Margin = new Thickness(2),
				Cursor = Cursors.Hand,
				Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold }
			};
			button.MouseLeftButtonUp += OnButtonReleased;
			return button;
		}

		private void OnButtonReleased(object sender, MouseButtonEventArgs args)
		{
			bool open = sender == _openButton;
			SetOpen(open);
			_onModeChanged(open);
			args.Handled = true;
		}
	}

	private const float IslandWidth = 760f;
	private const double SlowFrameIntervalSeconds = 1.0 / 30.0;
	private const double VolumeHintDurationSeconds = 0.9;
	private const double PreviewStartSeconds = 63;
	internal static readonly Song[] PreviewTracks =
	[
		new("Passionfruit", "Drake", "More Life", 299, "Glimbar.Assets.preview.passionfruit.jpg"),
		new("Whisper My Name", "Drake", "ICEMAN", 222, "Glimbar.Assets.preview.whisper-my-name.jpg"),
		new("poster boy", "2hollis", "2", 121, "Glimbar.Assets.preview.poster-boy.jpg"),
		new("炸弹爱", "Africakid & ATM Hanson", "GAMEBOI", 166, "Glimbar.Assets.preview.bomb-love.jpg"),
		new("机会到了我们出", "卡力老虎 & Jesse Margiela", "商业与玩法", 206, "Glimbar.Assets.preview.chance-is-here.jpg"),
		new("VOGUE (feat. Tame Impala & FKA twigs)", "Don Toliver", "NITROUS", 187, "Glimbar.Assets.preview.vogue.jpg")
	];

	private readonly Image _surfaceImage = new()
	{
		Stretch = Stretch.None,
		SnapsToDevicePixels = true,
		Focusable = false
	};
	private readonly IslandMetrics _metrics = IslandMetrics.Default;
	private readonly CardPanelController _cardPanels;
	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly SurfaceModeToggle _modeToggle;
	private readonly FocusTimer _focusTimer = new();
	private AppSettings _settings;
	private IslandSurfaceMode _mode = IslandSurfaceMode.Open;
	private PetSession? _previewPet;

	// The WPF dispatcher owns the renderer, its image buffers and both tick sources.
	private IslandRenderer? _renderer;
	private WriteableBitmap? _surfaceBitmap;
	private readonly SKImage?[] _albumCovers = new SKImage?[PreviewTracks.Length];
	private RenderPacing _renderPacing;
	private DispatcherTimer? _slowFrameTimer;
	private double _lastTickSeconds;
	private double _lastPresentSeconds = double.NegativeInfinity;
	private double _lastFrameDurationSeconds;
	private bool _forceFullFrame = true;
	private bool _isActive;
	private bool _isUnloading;
	private bool _hasBeenVisible;
	private bool _leftPreview;
	private Window? _owner;
	private double _minimizedAt = double.NaN;

	private float _renderScale = 1f;
	private float _islandLeft;
	private SKPoint? _pointerPosition;
	private double _hoverStartedSeconds = double.NaN;
	private bool _hoverExpanded;
	private double _suppressInteractionUntilSeconds = double.NegativeInfinity;
	private int _trackIndex = Random.Shared.Next(PreviewTracks.Length);
	private bool _isPlaying = true;
	private double _playbackSeconds = PreviewStartSeconds;
	private float _volume = 0.7f;
	private bool _isMuted;
	private double _volumeHintUntilSeconds = double.NegativeInfinity;

	private double ElapsedSeconds => _clock.Elapsed.TotalSeconds;

	public IslandSurfaceHost(AppSettings settings)
	{
		_settings = settings;
		EnsurePreviewPet();
		_cardPanels = new CardPanelController(_metrics);
		_cardPanels.SetMediaSessionAvailable(true);
		Height = 210;
		CornerRadius = new CornerRadius(14);
		BorderThickness = new Thickness(1);
		BorderBrush = IslandWindowHost.ControlBorderBrush;
		ClipToBounds = true;
		Cursor = Cursors.Arrow;
		_modeToggle = new SurfaceModeToggle(GlimbarLocalization.Translate("Resting"), GlimbarLocalization.Translate("Open"), OnModeChanged)
		{
			Margin = new Thickness(8, 0, 12, 8),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Bottom
		};
		Child = new Grid { Children = { _surfaceImage, CreateFooter() } };

		Loaded += OnLoaded;
		Unloaded += OnUnloaded;
		IsVisibleChanged += OnVisibilityChanged;
		SizeChanged += OnSizeChanged;
		_surfaceImage.MouseMove += OnImageMouseMove;
		_surfaceImage.MouseLeave += OnImageMouseLeave;
		_surfaceImage.MouseLeftButtonDown += OnImageMouseDown;
		_surfaceImage.MouseLeftButtonUp += OnImageMouseUp;
		_surfaceImage.MouseWheel += OnMouseWheel;
		_surfaceImage.LostMouseCapture += OnImageLostMouseCapture;
	}

	private Grid CreateFooter()
	{
		var hint = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Live preview. Point at the island, play, skip, scrub."),
			Foreground = new SolidColorBrush(Color.FromArgb(176, 239, 237, 232)),
			FontSize = 11,
			Margin = new Thickness(12, 0, 0, 10),
			VerticalAlignment = VerticalAlignment.Bottom,
			HorizontalAlignment = HorizontalAlignment.Left,
			IsHitTestVisible = false,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		Grid.SetColumn(_modeToggle, 1);
		return new Grid
		{
			VerticalAlignment = VerticalAlignment.Bottom,
			ColumnDefinitions =
			{
				new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
				new ColumnDefinition { Width = GridLength.Auto }
			},
			Children = { hint, _modeToggle }
		};
	}

	private void OnModeChanged(bool open)
	{
		_mode = open ? IslandSurfaceMode.Open : IslandSurfaceMode.Resting;
		InvalidateSurface();
	}

	public void ApplySettings(AppSettings settings, AppSettings? before)
	{
		_settings = settings;
		EnsurePreviewPet();
		if (before != null)
		{
			if (settings.Visualizer != before.Visualizer || settings.VisualizerColor != before.VisualizerColor ||
				settings.IdleShows != before.IdleShows || settings.IdlePet != before.IdlePet ||
				settings.IdlePetColor != before.IdlePetColor || settings.IdlePetName != before.IdlePetName)
			{
				SetMode(IslandSurfaceMode.Resting);
			}
			else if (settings.ProgressBar != before.ProgressBar || settings.MusicBackground != before.MusicBackground || settings.OpenSize != before.OpenSize)
			{
				SetMode(IslandSurfaceMode.Open);
			}
			if (settings.AnimationSpeed != before.AnimationSpeed || settings.HoverDelayMs != before.HoverDelayMs || settings.Shape != before.Shape)
			{
				_suppressInteractionUntilSeconds = ElapsedSeconds + 0.6;
			}
		}
		if (_renderer != null)
		{
			ApplySettingsToRenderer(_renderer);
		}
		InvalidateSurface();
	}

	private void EnsurePreviewPet()
	{
		PetKind kind = IdleFaceCatalog.ParsePetKind(_settings.IdlePet);
		if (_previewPet?.Definition.Kind == kind)
			return;
		_previewPet = new PetSession(kind, Environment.TickCount ^ GetHashCode());
	}

	private bool PreviewPetActive => _mode == IslandSurfaceMode.Resting &&
		IdleFaceCatalog.ParseFaceKind(_settings.IdleShows) == IdleFaceKind.Pet;

	private void SetMode(IslandSurfaceMode mode)
	{
		_mode = mode;
		_modeToggle.SetOpen(mode == IslandSurfaceMode.Open);
	}

	private void ApplySettingsToRenderer(IslandRenderer renderer)
	{
		ApplySettingsToRenderer(renderer, _cardPanels, _settings);
	}

	internal static void ApplySettingsToRenderer(IslandRenderer renderer, CardPanelController panels, AppSettings settings)
	{
		renderer.Theme = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom);
		renderer.OpenScale = settings.OpenScale;
		renderer.UseVisualizerBars = settings.Visualizer == "bars";
		renderer.UseThemeVisualizerColor = settings.VisualizerColor == "theme";
		renderer.UseAlbumBackground = LyricStyleCatalog.IsParticleStyle(settings.MusicBackground);
		renderer.ProgressBarStyle = LyricStyleCatalog.NormalizeStyle(settings.ProgressBar);
		renderer.HighContrast = SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		bool reduceMotion = SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		renderer.ReduceMotion = reduceMotion;
		panels.ReduceMotion = reduceMotion;
		panels.SetNotchShape(settings.Shape == IslandShape.Notch);
		panels.SetCornerRoundness(RevealGeometry.NormalizePercent(settings.CornerRoundness));
		panels.SetTopGap((settings.Shape == IslandShape.Notch) ? 0f : settings.TopGapDip);
		panels.SetTitleInPill(settings.TitleInPill);
		panels.AnimationSpeedMultiplier = AnimationSpeed.GetMultiplier(settings.AnimationSpeed);
		panels.SetIdleWidth(IdleFaceCatalog.GetMinWidth(IdleFaceCatalog.ParseFaceKind(settings.IdleShows), IslandMetrics.Default.IdleWidth));
	}

	private void OnLoaded(object sender, RoutedEventArgs args)
	{
		_owner = Window.GetWindow(this);
		if (_owner != null) _owner.StateChanged += OnOwnerStateChanged;
		UpdateActivity();
	}

	private void OnOwnerStateChanged(object? sender, EventArgs args) => UpdateActivity();

	private void UpdateActivity()
	{
		bool visible = IsLoaded && IsVisible && !_isUnloading;
		bool minimized = visible && _owner?.WindowState == WindowState.Minimized;
		if (minimized && double.IsNaN(_minimizedAt)) _minimizedAt = ElapsedSeconds;
		if (!minimized && !double.IsNaN(_minimizedAt))
		{
			if (visible && _isPlaying) AdvancePlayback(ElapsedSeconds - _minimizedAt);
			_minimizedAt = double.NaN;
		}
		SetActive(visible && !minimized);
	}

	private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
	{
		if (IsVisible)
		{
			if (_leftPreview)
			{
				RandomizePreviewTrack();
			}
			_hasBeenVisible = true;
			_leftPreview = false;
		}
		else if (_hasBeenVisible)
		{
			_leftPreview = true;
		}
		UpdateActivity();
	}

	private void OnSizeChanged(object sender, SizeChangedEventArgs args)
	{
		_surfaceBitmap = null;
		InvalidateSurface();
		Clip = new RectangleGeometry(new Rect(args.NewSize), 14, 14);
	}

	private void OnUnloaded(object sender, RoutedEventArgs args)
	{
		if (_owner != null) _owner.StateChanged -= OnOwnerStateChanged;
		_owner = null;
		SetActive(false);
		DisposeRenderer();
	}

	public void Unload()
	{
		_isUnloading = true;
		SetActive(false);
	}

	private void SetActive(bool active)
	{
		if (_isActive == active || (active && _isUnloading))
		{
			return;
		}
		_isActive = active;
		_forceFullFrame = true;
		SetRenderPacing(active ? RenderPacing.EveryFrame : RenderPacing.None);
	}

	private RenderPacing GetRenderPacing(IslandRenderer renderer, double now)
	{
		bool petAnimating = PreviewPetActive && !renderer.ReduceMotion;
		bool awaitingHover = !_hoverExpanded && !double.IsNaN(_hoverStartedSeconds);
		if (_forceFullFrame || _cardPanels.IsAnimating || awaitingHover ||
			(_pointerPosition.HasValue && (renderer.NeedsRedraw || renderer.NeedsAnimationFrame || _isPlaying)) ||
			now < _suppressInteractionUntilSeconds || now < _volumeHintUntilSeconds)
		{
			return RenderPacing.EveryFrame;
		}
		return _isPlaying || renderer.NeedsRedraw || renderer.NeedsAnimationFrame || petAnimating ? RenderPacing.Slow : RenderPacing.None;
	}

	private void SetRenderPacing(RenderPacing pacing)
	{
		if (pacing == _renderPacing)
		{
			return;
		}
		if (_renderPacing == RenderPacing.EveryFrame)
		{
			CompositionTarget.Rendering -= OnFrameTick;
		}
		else if (_renderPacing == RenderPacing.Slow)
		{
			_slowFrameTimer?.Stop();
		}
		if (_renderPacing == RenderPacing.None)
		{
			_lastTickSeconds = ElapsedSeconds;
		}
		_renderPacing = pacing;
		switch (pacing)
		{
			case RenderPacing.EveryFrame:
				CompositionTarget.Rendering += OnFrameTick;
				break;
			case RenderPacing.Slow:
				if (_slowFrameTimer == null)
				{
					_slowFrameTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
					{
						Interval = TimeSpan.FromSeconds(SlowFrameIntervalSeconds)
					};
					_slowFrameTimer.Tick += OnFrameTick;
				}
				_slowFrameTimer.Start();
				break;
		}
	}

	private void InvalidateSurface()
	{
		_forceFullFrame = true;
		if (_isActive)
		{
			SetRenderPacing(RenderPacing.EveryFrame);
		}
	}

	private void DisposeRenderer()
	{
		_surfaceBitmap = null;
		_previewGlassBackdrop = null;
		_backdrop?.Dispose();
		_backdrop = null;
		_renderer?.Dispose();
		_renderer = null;
		foreach (SKImage? cover in _albumCovers)
		{
			cover?.Dispose();
		}
		Array.Clear(_albumCovers);
		_forceFullFrame = true;
	}

	private IslandRenderer GetRenderer()
	{
		if (_renderer == null)
		{
			_renderer = new IslandRenderer(_metrics);
			ApplySettingsToRenderer(_renderer);
			_cardPanels.SnapToTargets();
		}
		return _renderer;
	}

	private void OnFrameTick(object? sender, EventArgs args)
	{
		if (!_isActive)
		{
			return;
		}
		try
		{
			if (!IsVisible || _owner is not { IsVisible: true })
			{
				SetActive(false);
				return;
			}
			double now = ElapsedSeconds;
			float elapsed = (float)Math.Clamp(now - _lastTickSeconds, 0, 0.1);
			_lastTickSeconds = now;
			if (_isPlaying)
			{
				AdvancePlayback(elapsed);
			}

			IslandRenderer renderer = GetRenderer();
			UpdateHoverState(renderer, now);
			_cardPanels.AdvanceAnimations(elapsed);
			if (ShouldPresent(renderer, now - _lastPresentSeconds))
			{
				_forceFullFrame = false;
				_lastPresentSeconds = now;
				long started = Stopwatch.GetTimestamp();
				PresentFrame(renderer, now);
				_lastFrameDurationSeconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
			}
			SetRenderPacing(_isActive ? GetRenderPacing(renderer, now) : RenderPacing.None);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Settings preview: " + exception);
			SetActive(false);
		}
	}

	private bool ShouldPresent(IslandRenderer renderer, double elapsed)
	{
		if (elapsed < _lastFrameDurationSeconds * 3)
		{
			return false;
		}
		return _forceFullFrame || _cardPanels.IsAnimating || renderer.NeedsRedraw ||
			((_isPlaying || renderer.NeedsAnimationFrame || (PreviewPetActive && !renderer.ReduceMotion)) && elapsed >= SlowFrameIntervalSeconds);
	}

	private void UpdateHoverState(IslandRenderer renderer, double now)
	{
		bool petMode = PreviewPetActive;
		_cardPanels.SetAnimateIdleFace(petMode);
		SKPoint? designPointer = _pointerPosition is SKPoint pointer ? ToDesignPoint(pointer) : null;
		bool overPet = petMode && designPointer is SKPoint petPoint &&
			renderer.HitTest(petPoint.X, petPoint.Y).Kind == IslandHit.Pet;
		if (_previewPet is { } pet)
		{
			pet.SetHover(now, overPet, overPet && designPointer is SKPoint hover
				? renderer.GetPetPointerDirection(hover.X, hover.Y) : 0);
		}
		bool hovered = designPointer is SKPoint hoverPoint &&
			SKRect.Inflate(renderer.GetIslandBounds(_cardPanels, IslandWidth), 6, 6).Contains(hoverPoint);
		if (!hovered || petMode)
		{
			_hoverStartedSeconds = double.NaN;
			_hoverExpanded = false;
		}
		else if (!_hoverExpanded)
		{
			if (double.IsNaN(_hoverStartedSeconds))
			{
				_hoverStartedSeconds = now;
			}
			_hoverExpanded = now - _hoverStartedSeconds >= HoverDelays.FromMilliseconds(_settings.HoverDelayMs).Normal;
		}
		bool keepOpen = hovered && _cardPanels.Mode == IslandMode.Expanded;
		_cardPanels.SetOpenRequested(now >= _suppressInteractionUntilSeconds &&
			(_mode == IslandSurfaceMode.Open || (!petMode && (_hoverExpanded || keepOpen))));
	}

	private SKPoint ToDesignPoint(SKPoint point)
	{
		return new SKPoint((point.X - _islandLeft) / _renderScale, point.Y / _renderScale);
	}

	private void ChangeTrack(int delta)
	{
		_renderer?.BeginTrackTransition(delta);
		_trackIndex = (_trackIndex + delta + PreviewTracks.Length) % PreviewTracks.Length;
		_playbackSeconds = 0;
		InvalidateSurface();
	}

	private void RandomizePreviewTrack()
	{
		_trackIndex = Random.Shared.Next(PreviewTracks.Length);
		_playbackSeconds = PreviewStartSeconds;
		_renderer?.BeginTrackTransition(0);
		InvalidateSurface();
	}

	private void AdvancePlayback(double elapsed)
	{
		_playbackSeconds += elapsed;
		while (_playbackSeconds >= PreviewTracks[_trackIndex].Length)
		{
			double remaining = _playbackSeconds - PreviewTracks[_trackIndex].Length;
			ChangeTrack(1);
			_playbackSeconds = remaining;
		}
	}

	private void OnImageMouseLeave(object sender, MouseEventArgs args)
	{
		_pointerPosition = null;
		InvalidateSurface();
	}

	private void OnImageLostMouseCapture(object sender, MouseEventArgs args)
	{
		_renderer?.PressedHit = Hit.None;
		InvalidateSurface();
	}

	private void OnImageMouseMove(object sender, MouseEventArgs args) => UpdatePointer(args.GetPosition(_surfaceImage));

	private (SKPoint Point, Hit Hit) UpdatePointer(Point position)
	{
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		var pixel = new SKPoint((float)(position.X * dpi.DpiScaleX), (float)(position.Y * dpi.DpiScaleY));
		_pointerPosition = pixel;
		SKPoint point = ToDesignPoint(pixel);
		if (_renderer is { PressedHit.Kind: IslandHit.MusicVolume } renderer)
		{
			UpdateVolumeFromPoint(renderer, point);
		}
		Hit hit = _renderer?.HitTest(point.X, point.Y) ?? Hit.None;
		_surfaceImage.Cursor = hit.Kind is IslandHit.None or IslandHit.Body ? Cursors.Arrow : Cursors.Hand;
		InvalidateSurface();
		return (point, hit);
	}

	private void OnImageMouseDown(object sender, MouseButtonEventArgs args)
	{
		var (point, hit) = UpdatePointer(args.GetPosition(_surfaceImage));
		if (_renderer != null)
		{
			_renderer.PressedHit = hit;
			if (hit.Kind == IslandHit.MusicVolume)
			{
				UpdateVolumeFromPoint(_renderer, point);
			}
		}
		_surfaceImage.CaptureMouse();
		args.Handled = true;
	}

	private void OnImageMouseUp(object sender, MouseButtonEventArgs args)
	{
		// ReleaseMouseCapture can synchronously clear PressedHit via LostMouseCapture.
		Hit pressed = _renderer?.PressedHit ?? Hit.None;
		_surfaceImage.ReleaseMouseCapture();
		args.Handled = true;
		var (point, released) = UpdatePointer(args.GetPosition(_surfaceImage));
		if (_renderer is not { } renderer)
		{
			return;
		}
		renderer.PressedHit = Hit.None;
		if (released.Kind != pressed.Kind)
		{
			return;
		}
		switch (released.Kind)
		{
			case IslandHit.PlayPause:
				renderer.StartPressBounce(released.Kind);
				_isPlaying = !_isPlaying;
				break;
			case IslandHit.Next:
			case IslandHit.Previous:
				renderer.StartPressBounce(released.Kind);
				ChangeTrack(released.Kind == IslandHit.Next ? 1 : -1);
				break;
			case IslandHit.Progress:
				double fraction = renderer.GetSeekFraction(point.X);
				if (fraction >= 0)
				{
					_playbackSeconds = fraction * PreviewTracks[_trackIndex].Length;
				}
				break;
			case IslandHit.MusicMute:
				_isMuted = !_isMuted;
				_volumeHintUntilSeconds = ElapsedSeconds + VolumeHintDurationSeconds;
				break;
			case IslandHit.Pet:
				renderer.StartPressBounce(released.Kind);
				_previewPet?.Interact(ElapsedSeconds);
				break;
		}
	}

	private void UpdateVolumeFromPoint(IslandRenderer renderer, SKPoint point)
	{
		float level = renderer.GetSliderValue(IslandHit.MusicVolume, point.X, point.Y);
		if (level >= 0)
		{
			SetVolume(level);
		}
	}

	private void SetVolume(float level)
	{
		_volume = level;
		_isMuted = false;
		_volumeHintUntilSeconds = ElapsedSeconds + VolumeHintDurationSeconds;
	}

	private void OnMouseWheel(object sender, MouseWheelEventArgs mouseWheelEvent)
	{
		if (_cardPanels.Mode == IslandMode.Expanded)
		{
			SetVolume(LyricStyleCatalog.QuantizeLevel(_isMuted ? 0f : _volume, mouseWheelEvent.Delta));
			InvalidateSurface();
			mouseWheelEvent.Handled = true;
		}
	}
}
