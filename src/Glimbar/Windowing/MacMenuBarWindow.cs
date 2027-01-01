using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class MacMenuBarWindow : Window
{
	private readonly MenuBarWorkArea _workArea;
	private readonly TaskbarOverlayRenderer _renderer = new() { Edge = IslandSide.Top };
	private GlassBackdropUnderlay? _glass;
	private int _glassBlur;
	private readonly Image _image = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
	private readonly Canvas _targets = new();
	private readonly Action<MenuBarItem, SKRectI, bool, bool> _invoke;
	private readonly Action _invalidate;
	private TaskbarScene? _scene;
	private MenuBarLayout? _layout;
	private string _language = GlimbarLocalization.CurrentLanguage.Code;
	private SKRect _island;
	private float _scale, _height;
	private bool _dirty = true;
	private string? _drag;
	private SKPointI _cursor;
	private TaskbarTrayDrop _drop;

	internal MacMenuBarWindow(Action<MenuBarItem, SKRectI, bool, bool> invoke, Action<int> wheel, Action invalidate)
	{
		_invoke = invoke;
		_invalidate = invalidate;
		_workArea = new MenuBarWorkArea(this, PlaceOnPrimaryDisplay);
		ShowInTaskbar = ShowActivated = Focusable = false;
		WindowStyle = WindowStyle.None;
		AllowsTransparency = Topmost = SnapsToDevicePixels = true;
		ResizeMode = ResizeMode.NoResize;
		Background = Brushes.Transparent;
		WindowStartupLocation = WindowStartupLocation.Manual;
		Left = Top = 0;
		Width = Height = 1;
		Opacity = 0;
		Content = new Grid { Children = { _image, _targets } };
		SourceInitialized += (_, _) =>
		{
			WallpaperGlassService.OnBackdropChanged += _invalidate;
			PopupService.SetToolWindowStyles(this);
			RefreshCaptureExclusion();
		};
		DpiChanged += (_, _) => PlaceOnPrimaryDisplay();
		IsVisibleChanged += (_, _) =>
		{
			if (!IsVisible) _glass?.Hide();
			else _dirty = true;
		};
		Closed += (_, _) =>
		{
			WallpaperGlassService.OnBackdropChanged -= _invalidate;
			_glass?.Dispose();
			_renderer.Dispose();
		};
		MouseLeave += (_, _) => _invalidate();
		PreviewMouseLeftButtonDown += (_, _) => _invalidate();
		PreviewMouseLeftButtonUp += (_, _) => _invalidate();
		MouseWheel += (_, e) =>
		{
			if (Hover()?.Slot is not { Kind: TaskbarSlotKind.Quick, Index: (int)QuickPart.Volume }) return;
			wheel(e.Delta);
			e.Handled = true;
		};
	}

	internal SKRectI TrayHostBounds { get; private set; }
	internal ThemePalette CardTheme(SKRectI slot, AppSettings settings) => _renderer.MenuCardTheme(slot.MidX, settings);
	internal SKRectI? TrayMoreBounds { get; private set; }
	internal int TrayCapacity => _layout?.TrayCapacity ?? 0;
	internal string? FirstFolded => _layout?.FirstFolded;
	internal SKRectI? StartBounds { get; private set; }
	internal IReadOnlyList<(string Id, SKRectI Bounds)> TrayIconPlacements { get; private set; } = [];
	internal bool NeedsAnimationFrame => IsVisible && (_dirty || _renderer.MenuAnimating);
	internal static bool RequiresSolidSurface(bool wallpaper, bool transparent) => (wallpaper || transparent) &&
		(SystemParameters.HighContrast || !transparent && !GlassBackdropUnderlay.UseSystemBlur());
	internal void ReleaseAppBar() => _workArea.Dispose();

	internal void RefreshCaptureExclusion()
	{
		var hwnd = new WindowInteropHelper(this).Handle;
		CaptureExclusionState.ApplyWindowDisplayAffinity(hwnd);
		_glass?.SyncCaptureExclusion(hwnd);
	}

	internal void PlaceOnPrimaryDisplay()
	{
		if (_height <= 0 || PresentationSource.FromVisual(this) == null ||
			System.Windows.Forms.Screen.PrimaryScreen?.Bounds is not { } screen) return;
		var bounds = _workArea.Reserve(new(screen.Left, screen.Top, screen.Right, screen.Bottom), (int)MathF.Ceiling(_height * _scale));
		if (bounds.IsEmpty)
		{
			TrayHostBounds = default;
			Opacity = 0;
			_glass?.Hide();
			return;
		}
		var dpi = VisualTreeHelper.GetDpi(this);
		if (TrayHostBounds == bounds && Width == bounds.Width / dpi.DpiScaleX && Height == bounds.Height / dpi.DpiScaleY) return;
		Width = bounds.Width / dpi.DpiScaleX;
		Height = bounds.Height / dpi.DpiScaleY;
		TrayHostBounds = bounds;
		Win32NativeApi.SetWindowPos(new WindowInteropHelper(this).Handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0014u);
		Opacity = 1;
		_layout = null;
		_dirty = true;
	}

	internal void SetTrayDragPreview(string? id, SKPointI screenPoint, TaskbarTrayDrop drop)
	{
		if ((_drag == null) != (id == null)) _scene = null;
		_drag = id;
		_cursor = screenPoint;
		_drop = drop;
		_dirty = true;
		_invalidate();
	}

	internal bool Update(TaskbarScene scene, TaskbarOverlayController primary, AppSettings settings, float height, NativeRect? island,
		float dt, bool reduceMotion, bool trayOpen, ref SKRectI? cardAnchor)
	{
		_workArea.Refresh(Environment.TickCount64);
		var source = primary.TaskbarRenderer;
		if (_scale != primary.RenderScale || _height != height)
		{
			_scale = primary.RenderScale;
			_height = height;
			_layout = null;
			PlaceOnPrimaryDisplay();
		}
		var strip = TrayHostBounds;
		if (strip.IsEmpty) return false;
		_renderer.SharedIconSizes = source.IconSizes;
		if (_language != GlimbarLocalization.CurrentLanguage.Code)
		{
			_language = GlimbarLocalization.CurrentLanguage.Code;
			_renderer.RefreshLanguageFonts();
			_scene = null;
		}
		var appearance = primary.PanelTheme;
		bool useWallpaper = TaskbarOverlayRenderer.UsesMenuWallpaper(appearance);
		bool solid = source.MenuHighContrast || RequiresSolidSurface(useWallpaper, settings.MenuBarTransparent);
		bool transparent = settings.MenuBarTransparent && !solid;
		var wallpaper = (useWallpaper || transparent) && !solid
			? WallpaperGlassService.RequestBackdrop() : null;
		_dirty |= !ReferenceEquals(wallpaper, _renderer.Backdrop);
		_renderer.Backdrop = wallpaper;
		if (_layout == null || _renderer.Theme != appearance || _renderer.MenuMaximized != source.MenuMaximized ||
			_renderer.MenuHighContrast != solid || _renderer.MenuTransparent != transparent)
		{
			_renderer.Theme = appearance;
			_renderer.MenuMaximized = source.MenuMaximized;
			_renderer.MenuHighContrast = solid;
			_renderer.ScreenOrigin = new(strip.Left, strip.Top);
			if (!transparent && (appearance.Glass || useWallpaper && !solid)
				&& GlassBackdropUnderlay.IsSupported)
			{
				var hwnd = new WindowInteropHelper(this).Handle;
				_glass ??= GlassBackdropUnderlay.TryCreate(hwnd);
				_glass?.SyncCaptureExclusion(hwnd);
				_glass?.SetBounds(strip.Left, strip.Top, strip.Width, strip.Height);
			}
			else
			{
				_glass?.Dispose();
				_glass = null;
			}
			_renderer.NativeGlassBackdrop = _glass != null;
			_dirty = true;
		}
		_dirty |= _glassBlur != DisplayColorFilter.GlassBlurPercent;
		_renderer.ReduceMotion = reduceMotion;
		_dirty |= _renderer.FreshToast != source.FreshToast || _renderer.ToastCount != source.ToastCount;
		_renderer.FreshToast = source.FreshToast;
		SKRect exclusion = island is { } bounds ? new((bounds.Left - strip.Left) / _scale, (bounds.Top - strip.Top) / _scale,
			(bounds.Right - strip.Left) / _scale, (bounds.Bottom - strip.Top) / _scale) : default;
		bool trayChanged = false;
		// Keep the opener while switching off Bluetooth or clearing the last notification.
		bool bluetoothOpen = false, bellOpen = false;
		if (cardAnchor is { } active && _layout != null)
			foreach (var item in _layout.Items)
			{
				if (ToScreen(item.Bounds) != active) continue;
				bluetoothOpen = item.Action == MenuAction.Bluetooth;
				bellOpen = item.Slot.Kind == TaskbarSlotKind.Bell;
				break;
			}
		bool settingsChanged = !ReferenceEquals(_renderer.MenuSettings, settings);
		if (_layout == null || !ReferenceEquals(scene, _scene) || settingsChanged ||
			_island != exclusion || _renderer.ToastCount != source.ToastCount ||
			_renderer.MenuNotificationsEnabled != source.MenuNotificationsEnabled || _renderer.MenuBluetoothOpen != bluetoothOpen ||
			_renderer.MenuBellOpen != bellOpen)
		{
			_renderer.MenuSettings = settings;
			_renderer.MenuBluetoothOpen = bluetoothOpen;
			_renderer.MenuBellOpen = bellOpen;
			_renderer.MenuNotificationsEnabled = source.MenuNotificationsEnabled;
			_renderer.ToastCount = source.ToastCount;
			var next = _renderer.BuildMenuBar(scene, strip.Width / _scale, strip.Height / _scale, exclusion, _drag != null);
			bool changed = _layout == null || !next.SameTargets(_layout);
			trayChanged = _layout == null || _scene == null || !ReferenceEquals(_scene.Tray, scene.Tray) &&
				!_scene.Tray.Select(icon => icon.Id).SequenceEqual(scene.Tray.Select(icon => icon.Id));
			if (changed)
			{
				if (cardAnchor is { } opener) cardAnchor = RemapOpener(opener, next);
				var previous = TrayIconPlacements;
				var arrow = TrayMoreBounds;
				SyncTargets(next);
				trayChanged |= arrow != TrayMoreBounds || !previous.SequenceEqual(TrayIconPlacements);
			}
			_dirty |= changed || settingsChanged || !ReferenceEquals(scene, _scene);
			_layout = next;
			_scene = scene;
			_island = exclusion;
		}
		var hover = Hover();
		SKRect? target = hover?.Bounds;
		var anchor = _drag != null ? (_drop.Zone == TaskbarTrayDropZone.Hidden ? TrayMoreBounds : null) : trayOpen ? TrayMoreBounds : cardAnchor;
		if (anchor != null) foreach (var item in _layout.Items)
			if (ToScreen(item.Bounds) == anchor) { target = item.Bounds; break; }
		_dirty |= _renderer.StepMenuBar(dt, target, hover != null && Mouse.LeftButton == MouseButtonState.Pressed, trayOpen, scene.Quick);
		if (_dirty)
		{
			PresentFrame(_layout, scene);
			_glassBlur = DisplayColorFilter.GlassBlurPercent;
			if (_glass != null && IsVisible)
			{
				_glass.UpdateShapes([GlassBackdropShape.RoundedRect(new(0, 0, strip.Width, strip.Height), 0f)]);
			}
			_dirty = false;
		}
		return trayChanged;
	}

	private SKRectI? RemapOpener(SKRectI opener, MenuBarLayout next)
	{
		if (_layout == null) return null;
		foreach (var item in _layout.Items)
			if (ToScreen(item.Bounds) == opener && next.FindOpener(item) is { } moved) return ToScreen(moved);
		return null;
	}

	private SKRectI ToScreen(SKRect r) => new(TrayHostBounds.Left + (int)MathF.Round(r.Left * _scale), TrayHostBounds.Top,
		TrayHostBounds.Left + (int)MathF.Round(r.Right * _scale), TrayHostBounds.Bottom);

	private MenuBarItem? Hover()
	{
		if (_layout == null || !IsMouseOver) return null;
		var p = Mouse.GetPosition(this);
		float x = (float)(p.X * _layout.Strip.Width / Width);
		foreach (var item in _layout.Items) if (item.Bounds.Contains(x, _layout.Strip.MidY)) return item;
		return null;
	}

	private void SyncTargets(MenuBarLayout layout)
	{
		var tray = new List<(string, SKRectI)>();
		TrayMoreBounds = null;
		StartBounds = null;
		int index = 0;
		double ratio = Width / layout.Strip.Width;
		foreach (var item in layout.Items)
		{
			if (item.Slot.Kind == TaskbarSlotKind.Tray) tray.Add((item.Slot.Key, ToScreen(item.Bounds)));
			if (item.Slot.Kind == TaskbarSlotKind.TrayMore) TrayMoreBounds = ToScreen(item.Bounds);
			if (item.Slot.Kind == TaskbarSlotKind.Start) StartBounds = ToScreen(item.Bounds);
			if (index == _targets.Children.Count) _targets.Children.Add(NewTarget());
			var button = (Button)_targets.Children[index++];
			button.Tag = item;
			AutomationProperties.SetName(button, item.Label);
			bool hint = item.Slot.Kind == TaskbarSlotKind.App ? item.Text != item.Label
				: item.Text == null && item.Slot.Kind != TaskbarSlotKind.Tray;
			button.ToolTip = hint ? item.Label : null;
			button.Width = item.Bounds.Width * ratio;
			button.Height = Height;
			Canvas.SetLeft(button, item.Bounds.Left * ratio);
		}
		if (index < _targets.Children.Count) _targets.Children.RemoveRange(index, _targets.Children.Count - index);
		TrayIconPlacements = tray;
	}

	// One hit surface per live slot keeps keyboard and automation actions on the same geometry as Skia.
	private Button NewTarget()
	{
		var button = new Button { Opacity = 0, Background = Brushes.Transparent };
		void Invoke(bool hover, bool right)
		{
			if (button.Tag is MenuBarItem item && _drag == null) _invoke(item, ToScreen(item.Bounds), hover, right);
		}
		button.MouseEnter += (_, _) => { _invalidate(); Invoke(true, false); };
		button.MouseLeave += (_, _) => _invalidate();
		button.Click += (_, _) => Invoke(false, false);
		button.MouseRightButtonUp += (_, _) => Invoke(false, true);
		return button;
	}

	private void PresentFrame(MenuBarLayout layout, TaskbarScene scene)
	{
		var strip = TrayHostBounds;
		if (_image.Source is not WriteableBitmap bitmap || bitmap.PixelWidth != strip.Width || bitmap.PixelHeight != strip.Height)
			_image.Source = bitmap = new WriteableBitmap(strip.Width, strip.Height, 96, 96, PixelFormats.Pbgra32, null);
		bitmap.Lock();
		try
		{
			var info = new SKImageInfo(strip.Width, strip.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var surface = SKSurface.Create(info, bitmap.BackBuffer, bitmap.BackBufferStride);
			surface.Canvas.Clear(SKColors.Transparent);
			if (_renderer.MenuTransparent)
			{
				// Layered windows let fully transparent pixels pass clicks through. Keep each slot clickable.
				using var hit = new SKPaint { Color = SKColors.Black.WithAlpha(1) };
				foreach (var item in layout.Items)
					surface.Canvas.DrawRect(item.Bounds.Left * _scale, 0, item.Bounds.Width * _scale, strip.Height, hit);
			}
			var pointer = TaskbarPointer.None;
			if (_drag != null)
			{
				pointer.DraggedTrayKey = _drag;
				pointer.DragPoint = new((_cursor.X - strip.Left) / _scale, (_cursor.Y - strip.Top) / _scale);
				if (_drop.Zone == TaskbarTrayDropZone.Bar)
				{
					foreach (var item in layout.Items)
					{
						if (item.Slot.Kind != TaskbarSlotKind.Tray) continue;
						if (_drop.BeforeKey == item.Slot.Key) { pointer.TrayInsertX = item.Bounds.Left; break; }
						pointer.TrayInsertX = item.Bounds.Right;
					}
				}
			}
			_renderer.DrawMenuBar(surface.Canvas, _scale, scene, layout, pointer);
			bitmap.AddDirtyRect(new(0, 0, strip.Width, strip.Height));
		}
		finally { bitmap.Unlock(); }
	}
}
