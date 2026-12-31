using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TaskbarSurfaceHost : Border
{
	private const float SwellRate = 14f;
	private const float SwellFollowRate = 28f;
	private const float SwellThreshold = 0.002f;
	private const double DemoDurationSeconds = 2.8;
	private const double DemoRestSeconds = 5.0;
	private static readonly TimeSpan SlowTickInterval = TimeSpan.FromMilliseconds(200);

	private readonly Image _surfaceImage = new()
	{
		Stretch = Stretch.None,
		SnapsToDevicePixels = true,
		Focusable = false
	};
	private readonly Grid _disabledOverlay;
	private readonly Stopwatch _clock = Stopwatch.StartNew();
	private readonly DispatcherTimer _tickTimer;
	private AppSettings _settings;
	private ThemePalette _theme;
	private ThemePalette _barTheme;
	private Window? _owner;
	private bool _active;
	private bool _unloaded;
	private bool _loadingData;
	private bool _renderingHooked;
	private bool _dirty = true;
	private bool _pointerInside;
	private Point _pointer;
	private double _lastTickSeconds;
	private double _nextDemoAt = double.NaN;
	private double _demoStartedAt = double.NaN;
	private float _swellAmount;
	private float _swellCenter;
	private float _swellTargetAmount;
	private float _swellTargetCenter;
	private float _renderScale = 1f;
	private float _verticalVirtualLength;
	private string _lastClockKey = "";

	private TaskbarPreviewData? _data;
	private TaskbarScene? _scene;
	private TaskbarArrangement? _layout;
	private TaskbarOverlayRenderer? _renderer;
	private TaskbarMenuPreview? _menuBar;
	private readonly Viewbox? _dropdown;
	private (ThemePalette Theme, bool Sound)? _dropdownStyle;
	private bool _refreshDropdown;

	private WriteableBitmap? _surfaceBitmap;
	private SKSurface? _surface;
	private nint _surfaceBuffer;
	private int _surfaceStride;
	private SKImage? _backdrop;
	private GlassBackdrop? _glassBackdrop;
	private Task<PreviewBackdrop>? _backdropTask;
	private (int Width, int Height, float Dpi)? _backdropRequested;
	private (int Width, int Height, float Dpi)? _backdropReady;
	private int _backdropGeneration;

	private double ElapsedSeconds => _clock.Elapsed.TotalSeconds;
	private bool ReduceMotion => SettingValueCoercion.CoerceBool(_settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
	private float TaskbarScale => AppSettings.NormalizeTaskbarScale(_settings.TaskbarScale) / 100f;
	private float TaskbarIconScale => AppSettings.NormalizeTaskbarIconScale(_settings.TaskbarIconScale) / 100f;

	private static AppSettings MenuSample(AppSettings settings) => settings with
	{
		MacMenuBar = true, TaskbarPosition = "bottom", TaskbarDock = false
	};

	public TaskbarSurfaceHost(AppSettings settings, Brush borderBrush, bool menuOnly = false)
	{
		if (menuOnly) settings = MenuSample(settings);
		_settings = settings;
		_theme = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom);
		_barTheme = settings.ResolveTaskbarTheme(_theme);
		Height = menuOnly ? 156 : ResolvePreviewHeight(settings.TaskbarPosition, settings.TaskbarScale);
		CornerRadius = new CornerRadius(14);
		BorderThickness = new Thickness(1);
		BorderBrush = borderBrush;
		ClipToBounds = true;
		Cursor = Cursors.Arrow;

		var disabledText = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Glimbar taskbar is off. Turn it on to preview it live."),
			FontSize = 12.5,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Color.FromArgb(238, 245, 243, 238)),
			TextAlignment = TextAlignment.Center,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 360
		};
		_disabledOverlay = new Grid
		{
			Background = new SolidColorBrush(Color.FromArgb(154, 0, 0, 0)),
			IsHitTestVisible = false,
			Visibility = menuOnly || settings.CustomTaskbar ? Visibility.Collapsed : Visibility.Visible,
			Children =
			{
				new Border
				{
					Background = new SolidColorBrush(Color.FromArgb(218, 28, 28, 32)),
					BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
					BorderThickness = new Thickness(1),
					CornerRadius = new CornerRadius(10),
					Padding = new Thickness(14, 8, 14, 9),
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center,
					Child = disabledText
				}
			}
		};
		Child = new Grid { Children = { _surfaceImage, _disabledOverlay } };
		if (menuOnly)
		{
			_dropdown = new Viewbox
			{
				HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
				IsHitTestVisible = false, StretchDirection = StretchDirection.DownOnly
			};
			KeyboardNavigation.SetTabNavigation(_dropdown, KeyboardNavigationMode.None);
			((Grid)Child).Children.Add(_dropdown);
		}

		_tickTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = SlowTickInterval };
		_tickTimer.Tick += OnSlowTick;
		Loaded += OnLoaded;
		Unloaded += OnUnloaded;
		IsVisibleChanged += OnVisibilityChanged;
		SizeChanged += OnSizeChanged;
		_surfaceImage.MouseMove += OnImageMouseMove;
		_surfaceImage.MouseLeave += OnImageMouseLeave;
	}

	private string _previewDevice = "";

	internal void SelectDisplay(string device, AppSettings settings)
	{
		_previewDevice = device;
		ApplySettings(settings, null);
	}

	public void ApplySettings(AppSettings settings, AppSettings? before)
	{
		if (_dropdown != null) settings = MenuSample(settings);
		else if (_previewDevice.Length != 0)
		{
			var layout = settings.TaskbarLayoutFor(_previewDevice);
			settings = settings.ForMonitor(_previewDevice) with { TaskbarScale = layout.Scale, TaskbarIconScale = layout.IconScale };
		}
		AppSettings previous = _settings;
		_settings = settings;
		_theme = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom);
		_barTheme = settings.ResolveTaskbarTheme(_theme);
		_disabledOverlay.Visibility = _dropdown != null || settings.CustomTaskbar ? Visibility.Collapsed : Visibility.Visible;
		int previousTaskbarScale = AppSettings.NormalizeTaskbarScale(previous.TaskbarScale);
		int taskbarScale = AppSettings.NormalizeTaskbarScale(settings.TaskbarScale);
		int previousIconScale = AppSettings.NormalizeTaskbarIconScale(previous.TaskbarIconScale);
		int iconScale = AppSettings.NormalizeTaskbarIconScale(settings.TaskbarIconScale);
		bool orientationChanged = ResolveSide(previous.TaskbarPosition) != ResolveSide(settings.TaskbarPosition) ||
			previous.TaskbarStyle != settings.TaskbarStyle;
		bool scaleChanged = previousTaskbarScale != taskbarScale;
		bool iconScaleChanged = previousIconScale != iconScale;
		if (_dropdown == null && (orientationChanged || (scaleChanged && ResolveSide(settings.TaskbarPosition) != IslandSide.Bottom)))
			Height = ResolvePreviewHeight(settings.TaskbarPosition, taskbarScale);
		bool reduceMotion = SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		if (!settings.CustomTaskbar || !settings.TaskbarDock || reduceMotion)
		{
			_demoStartedAt = double.NaN;
			_nextDemoAt = double.NaN;
			if (reduceMotion || !settings.TaskbarDock || !settings.CustomTaskbar)
			{
				_swellAmount = 0f;
				_swellCenter = 0f;
			}
		}
		if (_data != null) RebuildSceneAndLayout(orientationChanged || scaleChanged || iconScaleChanged || previous.MacMenuBar != settings.MacMenuBar);
		if (_active)
		{
			if (CanDemo && !_pointerInside && double.IsNaN(_demoStartedAt)) ScheduleDemo(0.25);
			_dirty = true;
			RenderNow();
		}
	}

	private bool CanDemo => _settings.CustomTaskbar && _settings.TaskbarDock && !ReduceMotion;

	private void OnLoaded(object sender, RoutedEventArgs args)
	{
		_owner = Window.GetWindow(this);
		if (_owner != null) _owner.StateChanged += OnOwnerStateChanged;
		UpdateActivity();
	}

	private void OnUnloaded(object sender, RoutedEventArgs args)
	{
		if (_owner != null) _owner.StateChanged -= OnOwnerStateChanged;
		_owner = null;
		_unloaded = true;
		SetActive(false);
		DisposePreview();
	}

	private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateActivity();

	private void OnOwnerStateChanged(object? sender, EventArgs args) => UpdateActivity();

	private void UpdateActivity()
	{
		bool visible = IsLoaded && IsVisible && !_unloaded;
		bool minimized = visible && _owner?.WindowState == WindowState.Minimized;
		SetActive(visible && !minimized);
	}

	private void SetActive(bool active)
	{
		if (_active == active || (active && _unloaded)) return;
		_active = active;
		if (active)
		{
			_lastTickSeconds = ElapsedSeconds;
			_tickTimer.Start();
			StartDataLoad();
			ScheduleDemo(0.6);
			_dirty = true;
			RenderNow();
		}
		else
		{
			_tickTimer.Stop();
			StopRendering();
			_pointerInside = false;
			_demoStartedAt = double.NaN;
			_nextDemoAt = double.NaN;
			_swellAmount = 0f;
			_swellCenter = 0f;
		}
	}

	private void StartDataLoad()
	{
		if (_data != null || _loadingData) return;
		_loadingData = true;
		Dispatcher dispatcher = Dispatcher;
		AppSettings snapshot = _settings;
		Thread worker = new(() =>
		{
			TaskbarPreviewData data;
			try
			{
				data = LoadPreviewData(snapshot);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Taskbar preview data: " + exception.Message);
				data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []);
			}
			dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => AdoptData(data)));
		})
		{
			IsBackground = true,
			Name = "Glimbar taskbar preview",
			Priority = ThreadPriority.BelowNormal
		};
		worker.SetApartmentState(ApartmentState.STA);
		worker.Start();
	}

	private void AdoptData(TaskbarPreviewData data)
	{
		_loadingData = false;
		if (_unloaded)
		{
			DisposePreviewData(data);
			return;
		}
		_data = data;
		RebuildSceneAndLayout(resetSwell: true);
		if (_active)
		{
			_dirty = true;
			RenderNow();
		}
	}

	private void RebuildSceneAndLayout(bool resetSwell)
	{
		if (_data == null) return;
		_scene = CreateScene(_data, _settings, DateTime.Now);
		EnsureRenderer();
		TaskbarOverlayRenderer renderer = _renderer!;
		IslandSide side = ResolveSide(_settings.TaskbarPosition);
		(float widthDip, float heightDip) = SurfaceSize();
		renderer.Theme = _barTheme;
		renderer.IsIslandStyle = ResolveIslandStyle(_settings.TaskbarStyle);
		renderer.MacMenuBarMode = _settings.MacMenuBar;
		renderer.CompactDock = _settings.CompactTaskbar;
		renderer.IconScale = TaskbarIconScale;
		renderer.ShowAppProgress = _settings.TaskbarAppProgress;
		renderer.Edge = side;
		renderer.Backdrop = _glassBackdrop;
		float barScale = TaskbarScale;
		if (_settings.MacMenuBar)
		{
			_menuBar ??= new TaskbarMenuPreview(_data, renderer.IconSizes);
			_menuBar.Configure(_settings, _theme, widthDip, barScale);
			_refreshDropdown = true;
		}
		else
		{
			_menuBar?.Dispose();
			_menuBar = null;
		}
		_renderScale = _menuBar?.Fit ?? 1f;
		if (side == IslandSide.Bottom)
		{
			_verticalVirtualLength = 0f;
			renderer.BarLength = widthDip / (barScale * _renderScale);
		}
		else
		{
			// Vertical bars are laid out along a virtual screen height, then scaled to fit the preview.
			renderer.BarLength = 0f;
			TaskbarArrangement natural = renderer.BuildArrangement(_scene);
			_verticalVirtualLength = ResolveVerticalVirtualLength(natural.Width);
			heightDip -= _menuBar?.HeightDip ?? 0f;
			if (_menuBar != null)
				_verticalVirtualLength = MathF.Max(_verticalVirtualLength, heightDip / (_renderScale * barScale));
			_renderScale = Math.Clamp(heightDip / (_verticalVirtualLength * barScale), 0.25f, 1f);
			renderer.BarLength = _verticalVirtualLength;
		}
		_layout = renderer.BuildArrangement(_scene);
		if (resetSwell)
		{
			_swellAmount = 0f;
			_swellCenter = 0f;
		}
		_dirty = true;
	}

	private void EnsureRenderer()
	{
		_renderer ??= new TaskbarOverlayRenderer();
	}

	private void ConfigureRenderer()
	{
		if (_renderer == null) return;
		IslandSide side = ResolveSide(_settings.TaskbarPosition);
		(float widthDip, float heightDip) = SurfaceSize();
		(float layoutWidth, _, _) = LayoutMetrics(side, widthDip, heightDip);
		_renderer.Theme = _barTheme;
		_renderer.IsIslandStyle = ResolveIslandStyle(_settings.TaskbarStyle);
		_renderer.IconScale = TaskbarIconScale;
		_renderer.Edge = side;
		_renderer.BarLength = layoutWidth;
		_renderer.Backdrop = _glassBackdrop;
	}

	private (float LayoutWidth, float LayoutHeight, float Scale) LayoutMetrics(IslandSide side, float widthDip, float heightDip)
	{
		float barScale = TaskbarScale;
		if (side == IslandSide.Bottom)
		{
			float scale = barScale * _renderScale;
			return (widthDip / scale, heightDip / scale, scale);
		}
		float virtualLength = _verticalVirtualLength > 0f ? _verticalVirtualLength : widthDip;
		float verticalScale = (_renderScale > 0f ? _renderScale : 1f) * barScale;
		return (virtualLength, widthDip / verticalScale, verticalScale);
	}

	private (float Width, float Height) SurfaceSize()
	{
		float width = (float)_surfaceImage.ActualWidth;
		float height = (float)_surfaceImage.ActualHeight;
		if (width < 8f) width = MathF.Max(8f, (float)ActualWidth - 2f);
		if (height < 8f) height = MathF.Max(8f, (float)ActualHeight - 2f);
		return (width, height);
	}

	private float GetDpiScale() => (float)VisualTreeHelper.GetDpi(this).DpiScaleX;

	private void OnSizeChanged(object sender, SizeChangedEventArgs args)
	{
		if (_dropdown != null && args.WidthChanged)
			Height = Math.Clamp(Math.Round(args.NewSize.Width * .325), 100, 190);
		Clip = new RectangleGeometry(new Rect(args.NewSize), CornerRadius.TopLeft, CornerRadius.TopLeft);
		ReleaseSurfaceBitmap(clearImage: false);
		ResetBackdrop();
		if (_data != null) RebuildSceneAndLayout(resetSwell: true);
		_dirty = true;
		if (_active) RenderNow();
	}

	private void OnImageMouseMove(object sender, MouseEventArgs args)
	{
		if (!_active || _unloaded) return;
		_pointer = args.GetPosition(_surfaceImage);
		_pointerInside = true;
		_demoStartedAt = double.NaN;
		_nextDemoAt = double.NaN;
		if (CanDemo || (_menuBar != null && !ReduceMotion))
		{
			StartRendering();
		}
		else
		{
			UpdateSwell(ElapsedSeconds, 0f, snap: true);
			RenderNow();
		}
	}

	private void OnImageMouseLeave(object sender, MouseEventArgs args)
	{
		if (!_active || _unloaded) return;
		_pointerInside = false;
		if (CanDemo || (_menuBar != null && !ReduceMotion))
		{
			ScheduleDemo(1.2);
			StartRendering();
		}
		else
		{
			UpdateSwell(ElapsedSeconds, 0f, snap: true);
			RenderNow();
		}
	}

	private void StartRendering()
	{
		if (_renderingHooked || _unloaded) return;
		_renderingHooked = true;
		_lastTickSeconds = ElapsedSeconds;
		CompositionTarget.Rendering += OnFrameTick;
	}

	private void StopRendering()
	{
		if (!_renderingHooked) return;
		CompositionTarget.Rendering -= OnFrameTick;
		_renderingHooked = false;
	}

	private void OnFrameTick(object? sender, EventArgs args)
	{
		if (!_active || _unloaded)
		{
			StopRendering();
			return;
		}
		double now = ElapsedSeconds;
		float elapsed = (float)Math.Clamp(now - _lastTickSeconds, 0, 0.1);
		_lastTickSeconds = now;
		AdoptBackdropIfReady();
		UpdateSwell(now, elapsed, snap: false);
		RenderNow();
		bool settled = MathF.Abs(_swellAmount - _swellTargetAmount) <= SwellThreshold &&
			(_swellAmount <= SwellThreshold || MathF.Abs(_swellCenter - _swellTargetCenter) <= 0.05f);
		if (_menuBar?.Animating != true && (!CanDemo || (settled && double.IsNaN(_demoStartedAt))))
		{
			StopRendering();
		}
	}

	private void OnSlowTick(object? sender, EventArgs args)
	{
		if (!_active || _unloaded) return;
		bool render = AdoptBackdropIfReady() || _dirty;
		if (ClockKey() != _lastClockKey) render = true;
		if (CanDemo && !_pointerInside && double.IsNaN(_demoStartedAt) && !double.IsNaN(_nextDemoAt) && ElapsedSeconds >= _nextDemoAt)
		{
			_demoStartedAt = ElapsedSeconds;
			_nextDemoAt = double.NaN;
			StartRendering();
		}
		if (render) RenderNow();
	}

	private void ScheduleDemo(double delaySeconds)
	{
		if (!CanDemo || !_active || _unloaded)
		{
			_nextDemoAt = double.NaN;
			return;
		}
		_nextDemoAt = ElapsedSeconds + delaySeconds;
	}

	private void UpdateSwell(double now, float elapsed, bool snap)
	{
		float targetAmount = 0f;
		float targetCenter = _swellCenter;
		bool dockAvailable = _settings.CustomTaskbar && _settings.TaskbarDock && _layout != null && _scene != null;
		if (dockAvailable)
		{
			IslandSide side = ResolveSide(_settings.TaskbarPosition);
			(float widthDip, float heightDip) = SurfaceSize();
			(float layoutWidth, float layoutHeight, float scale) = LayoutMetrics(side, widthDip, heightDip);
			float renderScale = GetDpiScale() * scale;
			float origin = TaskbarOverlayRenderer.GetSlotOriginX(layoutWidth, _layout!, renderScale);
			if (_pointerInside)
			{
				(float logicalX, float logicalY) = MapPointer(_pointer, side, widthDip, scale);
				DockSwell? current = CurrentSwell();
				SKRect bounds = TaskbarOverlayRenderer.GetBarBounds(layoutWidth, layoutHeight,
					_layout!.Width + (current?.Extra ?? 0f), renderScale,
					ResolveIslandStyle(_settings.TaskbarStyle) ? TaskbarOverlayRenderer.IslandInsetDip : 0f);
				if (logicalX >= bounds.Left && logicalX <= bounds.Right && logicalY <= bounds.Bottom &&
					logicalY >= bounds.Top - TaskbarOverlayRenderer.GetDockLift(current, logicalX - origin))
				{
					targetAmount = 1f;
					targetCenter = logicalX - origin;
				}
			}
			else if (!double.IsNaN(_demoStartedAt))
			{
				double t = (now - _demoStartedAt) / DemoDurationSeconds;
				if (t >= 1.0)
				{
					_demoStartedAt = double.NaN;
					ScheduleDemo(DemoRestSeconds);
				}
				else
				{
					(float start, float end) = GetDemoSpan();
					double eased = t < 0.5 ? 2.0 * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 2.0) / 2.0;
					targetCenter = (float)(start + (end - start) * eased);
					targetAmount = (float)Math.Clamp(Math.Min(t / 0.14, (1.0 - t) / 0.18), 0.0, 1.0);
				}
			}
		}
		_swellTargetAmount = targetAmount;
		_swellTargetCenter = targetAmount > 0f ? targetCenter : 0f;
		if (snap)
		{
			_swellAmount = targetAmount;
			_swellCenter = targetAmount > 0f ? targetCenter : 0f;
			if (_swellAmount <= SwellThreshold)
			{
				_swellAmount = 0f;
				_swellCenter = 0f;
			}
			return;
		}
		if (targetAmount > 0.001f)
		{
			if (_swellAmount <= SwellThreshold) _swellCenter = targetCenter;
			else _swellCenter += (targetCenter - _swellCenter) * (1f - MathF.Exp(-elapsed * SwellFollowRate));
		}
		_swellAmount += (targetAmount - _swellAmount) * (1f - MathF.Exp(-elapsed * SwellRate));
		if (MathF.Abs(targetAmount - _swellAmount) < SwellThreshold)
		{
			_swellAmount = targetAmount;
			if (_swellAmount == 0f) _swellCenter = 0f;
		}
	}

	private (float Start, float End) GetDemoSpan()
	{
		if (_layout == null) return (0f, 0f);
		float start = float.NaN, end = float.NaN;
		foreach (PlacedSlot placed in _layout.Slots)
		{
			if (!TaskbarLayoutMetrics.IsDockableKind(placed.Slot.Kind, _settings.TaskbarTrayDock)) continue;
			float center = placed.X + placed.Slot.Width / 2f;
			if (float.IsNaN(start)) start = center;
			end = center;
		}
		return float.IsNaN(start) ? (0f, 0f) : (start, end);
	}

	private (float X, float Y) MapPointer(Point pointer, IslandSide side, float widthDip, float scale)
	{
		if (side == IslandSide.Bottom) return ((float)pointer.X / scale, (float)pointer.Y / scale);
		float along = (float)pointer.Y - (_menuBar?.HeightDip ?? 0f);
		return (along / scale, (side == IslandSide.Left ? widthDip - (float)pointer.X : (float)pointer.X) / scale);
	}

	private DockSwell? CurrentSwell()
	{
		if (_layout == null || !_settings.CustomTaskbar || !_settings.TaskbarDock || _swellAmount <= SwellThreshold)
		{
			return null;
		}
		return TaskbarLayoutMetrics.BuildDockSwell(_layout, _swellCenter, _swellAmount, _settings.TaskbarDockSize, _settings.TaskbarTrayDock);
	}

	private string ClockKey() => _settings.MacMenuBar && (_settings.CompactMenuBar || !_settings.MenuBarShowClock)
		? "" : DateTime.Now.ToString(_settings.TaskbarClockSeconds ? "yyyyMMddHHmmss" : "yyyyMMddHHmm", CultureInfo.InvariantCulture);

	private void RenderNow()
	{
		if (!_active || _unloaded) return;
		try
		{
			if (!PresentFrame()) return;
			_dirty = false;
			_lastClockKey = ClockKey();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar preview: " + exception);
			StopRendering();
		}
	}

	private bool PresentFrame()
	{
		(float widthDip, float heightDip) = SurfaceSize();
		if (widthDip < 8f || heightDip < 8f) return false;
		DpiScale dpi = VisualTreeHelper.GetDpi(this);
		int widthPx = (int)Math.Round(widthDip * dpi.DpiScaleX);
		int heightPx = (int)Math.Round(heightDip * dpi.DpiScaleY);
		if (widthPx < 8 || heightPx < 8) return false;
		EnsureBackdrop(widthPx, heightPx, (float)dpi.DpiScaleX);
		WriteableBitmap? bitmap = _surfaceBitmap;
		if (bitmap == null || bitmap.PixelWidth != widthPx || bitmap.PixelHeight != heightPx)
		{
			_surface?.Dispose();
			_surface = null;
			_surfaceBuffer = 0;
			_surfaceStride = 0;
			bitmap = new WriteableBitmap(widthPx, heightPx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32, null);
			_surfaceBitmap = bitmap;
			_surfaceImage.Source = bitmap;
		}
		bitmap.Lock();
		try
		{
			var info = new SKImageInfo(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul);
			if (_surface == null || _surfaceBuffer != bitmap.BackBuffer || _surfaceStride != bitmap.BackBufferStride)
			{
				_surface?.Dispose();
				_surface = SKSurface.Create(info, bitmap.BackBuffer, bitmap.BackBufferStride);
				_surfaceBuffer = bitmap.BackBuffer;
				_surfaceStride = bitmap.BackBufferStride;
			}
			if (_surface == null) return false;
			SKCanvas canvas = _surface.Canvas;
			canvas.Clear(SKColors.Transparent);
			if (_backdrop != null && _backdrop.Width == widthPx && _backdrop.Height == heightPx)
			{
				canvas.DrawImage(_backdrop, 0f, 0f, new SKSamplingOptions(SKFilterMode.Nearest));
			}
			else
			{
				DrawFallbackBackdrop(canvas, widthPx, heightPx);
			}
			DrawTaskbar(canvas, (float)dpi.DpiScaleX, widthDip, heightDip, widthPx);
			bitmap.AddDirtyRect(new Int32Rect(0, 0, widthPx, heightPx));
			return true;
		}
		finally
		{
			bitmap.Unlock();
		}
	}

	private void DrawTaskbar(SKCanvas canvas, float dpiScale, float widthDip, float heightDip, int widthPx)
	{
		if (_data == null || _scene == null || _layout == null) return;
		IslandSide side = ResolveSide(_settings.TaskbarPosition);
		(float layoutWidth, float layoutHeight, float scale) = LayoutMetrics(side, widthDip, heightDip);
		EnsureRenderer();
		ConfigureRenderer();
		TaskbarOverlayRenderer renderer = _renderer!;
		TaskbarScene scene = _scene with { Now = DateTime.Now };
		_menuBar?.Draw(canvas, dpiScale, scene, _glassBackdrop, ElapsedSeconds,
			_pointerInside ? new SKPoint((float)_pointer.X, (float)_pointer.Y) : null);
		if (_dropdown != null && _menuBar != null)
		{
			DrawDropdown(canvas, _dropdown, _menuBar, dpiScale, widthDip, heightDip);
			return;
		}
		var pointer = TaskbarPointer.None;
		float renderScale = dpiScale * scale;
		float origin = TaskbarOverlayRenderer.GetSlotOriginX(layoutWidth, _layout, renderScale);
		DockSwell? swell = CurrentSwell();
		if (swell != null) pointer.Swell = swell;
		if (_pointerInside && _layout.Slots.Count > 0)
		{
			(float logicalX, float logicalY) = MapPointer(_pointer, side, widthDip, scale);
			SKRect bounds = TaskbarOverlayRenderer.GetBarBounds(layoutWidth, layoutHeight,
				_layout.Width + (swell?.Extra ?? 0f), renderScale,
				ResolveIslandStyle(_settings.TaskbarStyle) ? TaskbarOverlayRenderer.IslandInsetDip : 0f);
			if (logicalX >= bounds.Left && logicalX <= bounds.Right && logicalY <= bounds.Bottom &&
				logicalY >= bounds.Top - TaskbarOverlayRenderer.GetDockLift(swell, logicalX - origin))
			{
				int hover = swell != null
					? TaskbarLayoutMetrics.HitTestDockIndex(_layout, swell, logicalX - origin)
					: TaskbarLayoutBuilder.HitTestSlot(_layout, logicalX - origin);
				if (hover >= 0 && hover < _layout.Slots.Count)
				{
					pointer.Hover = hover;
					PlacedSlot placed = _layout.Slots[hover];
					if ((side == IslandSide.Bottom || _renderScale > 0.85f) && placed.Slot.Kind == TaskbarSlotKind.App &&
						placed.Slot.Index >= 0 && placed.Slot.Index < _scene.Apps.Count)
					{
						pointer.Label = _scene.Apps[placed.Slot.Index].Name;
						float center = swell != null
							? swell.Offsets[hover] + swell.Widths[hover] / 2f
							: placed.X + placed.Slot.Width / 2f;
						pointer.LabelX = origin + center;
					}
				}
			}
		}
		canvas.Save();
		try
		{
			if (side != IslandSide.Bottom)
			{
				canvas.Translate(side == IslandSide.Left ? widthPx : 0f, (_menuBar?.HeightDip ?? 0f) * dpiScale);
				canvas.Concat(TaskbarOverlayRenderer.GetEdgeTransform(side));
			}
			renderer.DrawTaskbar(canvas, renderScale, layoutWidth, layoutHeight, scene, _layout, _layout.Width, pointer, clear: false);
		}
		finally
		{
			canvas.Restore();
		}
	}

	private void DrawDropdown(SKCanvas canvas, Viewbox dropdown, TaskbarMenuPreview menu, float dpi, float width, float height)
	{
		if (_refreshDropdown)
		{
			_refreshDropdown = false;
			dropdown.Margin = new Thickness(0, menu.HeightDip + 5, 9, 9);
			var palette = menu.CardTheme(_settings);
			if (_dropdownStyle != (palette, menu.ShowsSound))
			{
				if (menu.ShowsSound)
					dropdown.Child = TrayCardCoordinator.CreateSoundPreview(palette, .68f, false,
						[new("speakers", GlimbarLocalization.Translate("Speakers"), true)]);
				else
				{
					var center = new TrayCardView(palette, TrayCardKind.ControlCenter, new WindowIconService(), () => { });
					var ui = center.ControlCenterControls(null);
					ui.Update(new(true, true, false, false, new(true, 82), new(.68f, false)), false);
					ui.Networks(new(WifiAccess.Ready, [new("Studio", 98, true, true)]));
					dropdown.Child = center;
				}
				_dropdownStyle = (palette, menu.ShowsSound);
			}
			var preview = (TrayCardView)dropdown.Child;
			dropdown.MaxWidth = preview.Width * menu.Fit * TaskbarScale;
			preview.SetMenuGlass(!SystemParameters.HighContrast && _settings.HigherContrast != true);
			dropdown.Measure(new Size(width, height));
		}
		// Blur only the wallpaper under the plate, never the text or the menu bar.
		if (_backdrop == null || dropdown.Child is not TrayCardView card || card.Plate.Background.Opacity >= 1) return;
		var margin = dropdown.Margin;
		float w = (float)(dropdown.DesiredSize.Width - margin.Right) * dpi;
		float h = (float)(dropdown.DesiredSize.Height - margin.Top - margin.Bottom) * dpi;
		if (w <= 0 || h <= 0) return;
		var rect = SKRect.Create((width - (float)margin.Right) * dpi - w, (float)margin.Top * dpi, w, h);
		using var clip = new SKRoundRect(rect, w * .08f);
		float sigma = DisplayColorFilter.BlurLook.Sigma * dpi * 2;
		using var blur = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
		using var paint = new SKPaint { ImageFilter = blur };
		canvas.Save();
		canvas.ClipRoundRect(clip, antialias: true);
		canvas.DrawImage(_backdrop, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint);
		canvas.Restore();
	}

	private static void DrawFallbackBackdrop(SKCanvas canvas, int width, int height)
	{
		using var paint = new SKPaint { IsAntialias = true };
		using (SKShader gradient = SKShader.CreateLinearGradient(new SKPoint(0f, 0f), new SKPoint(width, height),
			[new SKColor(38, 35, 48), new SKColor(15, 15, 19)], SKShaderTileMode.Clamp))
		{
			paint.Shader = gradient;
			canvas.DrawRect(0f, 0f, width, height, paint);
		}
		using (SKShader glow = SKShader.CreateRadialGradient(new SKPoint(width * 0.82f, 0f), width * 0.6f,
			[new SKColor(127, 82, 159, 92), new SKColor(127, 82, 159, 0)], SKShaderTileMode.Clamp))
		{
			paint.Shader = glow;
			canvas.DrawRect(0f, 0f, width, height, paint);
		}
	}

	private void EnsureBackdrop(int widthPx, int heightPx, float dpiScale)
	{
		var request = (widthPx, heightPx, dpiScale);
		if (_backdropReady == request || _backdropRequested == request) return;
		Task<PreviewBackdrop>? previous = _backdropTask;
		_backdropTask = null;
		DiscardBackdropTask(previous);
		_backdropRequested = request;
		_backdropReady = null;
		_glassBackdrop = null;
		if (_renderer != null) _renderer.Backdrop = null;
		_backdrop?.Dispose();
		_backdrop = null;
		int generation = ++_backdropGeneration;
		_backdropTask = Task.Run(() => new PreviewBackdrop(generation,
			IslandSurfaceHost.CreatePreviewBackdrop(widthPx, heightPx, dpiScale: dpiScale), widthPx, heightPx, dpiScale));
	}

	private bool AdoptBackdropIfReady()
	{
		Task<PreviewBackdrop>? task = _backdropTask;
		if (task == null || !task.IsCompleted) return false;
		_backdropTask = null;
		if (task.Status != TaskStatus.RanToCompletion)
		{
			_backdropReady = null;
			return false;
		}
		PreviewBackdrop result = task.Result;
		if (result.Generation != _backdropGeneration || _unloaded)
		{
			result.Image?.Dispose();
			return false;
		}
		SKImage? old = _backdrop;
		_backdrop = result.Image;
		_refreshDropdown = true;
		_backdropReady = _backdrop != null ? (result.Width, result.Height, result.Dpi) : null;
		_glassBackdrop = _backdrop == null ? null : new GlassBackdrop(_backdrop, new SKPointI(0, 0),
			IslandSurfaceHost.EstimatePreviewLuminance(_backdrop), 1f);
		if (_renderer != null) _renderer.Backdrop = _glassBackdrop;
		old?.Dispose();
		_dirty = true;
		return _backdrop != null;
	}

	private void ResetBackdrop()
	{
		Task<PreviewBackdrop>? task = _backdropTask;
		_backdropTask = null;
		DiscardBackdropTask(task);
		_backdropGeneration++;
		_backdropRequested = null;
		_backdropReady = null;
		_glassBackdrop = null;
		if (_renderer != null) _renderer.Backdrop = null;
		_backdrop?.Dispose();
		_backdrop = null;
	}

	private static void DiscardBackdropTask(Task<PreviewBackdrop>? task)
	{
		if (task == null) return;
		_ = task.ContinueWith(static completed =>
		{
			if (completed.Status == TaskStatus.RanToCompletion) completed.Result.Image?.Dispose();
		}, TaskScheduler.Default);
	}

	private void ReleaseSurfaceBitmap(bool clearImage)
	{
		_surface?.Dispose();
		_surface = null;
		_surfaceBuffer = 0;
		_surfaceStride = 0;
		_surfaceBitmap = null;
		if (clearImage) _surfaceImage.Source = null;
	}

	private void DisposePreview()
	{
		_tickTimer.Stop();
		StopRendering();
		ResetBackdrop();
		ReleaseSurfaceBitmap(clearImage: true);
		_renderer?.Dispose();
		_renderer = null;
		_menuBar?.Dispose();
		_menuBar = null;
		DisposePreviewData(_data);
		_data = null;
		_scene = null;
		_layout = null;
	}

	private sealed record PreviewBackdrop(int Generation, SKImage? Image, int Width, int Height, float Dpi);
}
