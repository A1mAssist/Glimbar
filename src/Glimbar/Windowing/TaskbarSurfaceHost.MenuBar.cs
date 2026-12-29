using System;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

// The preview shares its wallpaper, clock, artwork and frame loop with the Dock below.
internal sealed class TaskbarMenuPreview : IDisposable
{
	private readonly TaskbarOverlayRenderer _bar = new() { Edge = IslandSide.Top };
	private readonly IslandRenderer _island = new(IslandMetrics.Default) { Side = IslandSide.Top, MediaMeterAvailable = true };
	private readonly CardPanelController _panels = new(IslandMetrics.Default);
	private readonly MediaSnapshot _media;
	private readonly SKImage? _cover;
	private float _width;
	private float _height;
	private float _scale;
	private float _islandScale;
	private float _stageWidth;
	private SKRect _islandBounds;
	private MenuBarLayout? _layout;
	private long _clockTick;
	private double _previousFrame;

	internal float Fit { get; private set; }
	internal float HeightDip => _height * _scale;
	internal ThemePalette CardTheme(AppSettings settings) => _bar.MenuCardTheme(int.MaxValue, settings);
	internal bool Animating => _bar.MenuAnimating;
	internal bool ShowsSound => _layout?.Items.Exists(static item =>
		item.Slot.Kind == TaskbarSlotKind.Quick && item.Slot.Index == (int)QuickPart.Volume) == true;

	internal TaskbarMenuPreview(TaskbarPreviewData data, TaskbarIconSizes? iconSizes = null)
	{
		_bar.SharedIconSizes = iconSizes;
		var track = IslandSurfaceHost.PreviewTracks[data.TrackIndex];
		_cover = data.Cover;
		_media = MediaSnapshot.Empty with
		{
			HasSession = true, IsPlaying = true, Title = track.Title, Artist = track.Artist,
			Album = track.Album, ArtworkVersion = data.TrackIndex + 1
		};
	}

	internal void Configure(AppSettings settings, ThemePalette theme, float widthDip, float barScale)
	{
		// Fit the whole desktop, not just the right-hand tray. Keep the user's relative scales.
		_layout = null;
		widthDip = Math.Max(widthDip, 1f);
		Fit = MathF.Min(1f, widthDip / 1024f);
		_scale = Fit * barScale;
		_width = widthDip / _scale;
		float size = Math.Clamp(settings.Size, AppSettings.MinSize, AppSettings.MaxSize) / 100f;
		IslandSurfaceHost.ApplySettingsToRenderer(_island, _panels, settings);
		_bar.ReduceMotion = _island.ReduceMotion;
		_bar.Theme = theme;
		_bar.MenuHighContrast = _island.HighContrast || MacMenuBarWindow.RequiresSolidSurface(_bar.MenuUsesWallpaper, settings.MenuBarTransparent);
		_bar.MenuNotificationsEnabled = settings.NotificationsPanel;
		_bar.MenuSettings = settings;
		_islandBounds = default;
		if (IslandWindow.GetRequestedEdge(settings.Position) != IslandEdge.Top)
		{
			_height = MenuBarLayout.Height;
			return;
		}

		_islandScale = size / barScale;
		_panels.SetCompactMetrics(MenuBarLayout.MetricsForIsland(_panels.IsNotchShape, _panels.TopGap, _islandScale));
		_height = MenuBarLayout.HeightForIsland(_panels, _islandScale);
		_panels.SetMediaSessionAvailable(true);
		_panels.SetCompactMediaTitleWidth(_island.MeasureCompactMediaWidth(_media, _panels.CompactArtworkInset));
		_panels.SnapToTargets();
		float half = Math.Min(_width, IslandMetrics.Default.ExpandedWidth * Math.Max(1f, settings.OpenScale) * _islandScale) / 2f;
		float margin = half + settings.EdgeMargin * _islandScale;
		float center = settings.Position switch
		{
			IslandPosition.Left => margin,
			IslandPosition.Right => _width - margin,
			_ => _width * settings.HorizontalPositionPercent / 100f
		};
		_stageWidth = 2f * Math.Clamp(center, half, _width - half) / _islandScale;
		SKRect bounds = _island.GetIslandBounds(_panels, _stageWidth);
		_islandBounds = SKMatrix.CreateScale(_islandScale, _islandScale).MapRect(bounds);
	}

	internal void Draw(SKCanvas canvas, float dpiScale, TaskbarScene scene, GlassBackdrop? backdrop, double now, SKPoint? pointer = null)
	{
		float scale = _scale * dpiScale;
		_bar.Backdrop = backdrop;
		long tick = scene.Now.Ticks / (scene.ShowClockSeconds ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute);
		if (_layout == null || tick != _clockTick)
		{
			_clockTick = tick;
			_layout = _bar.BuildMenuBar(scene, _width, _height, _islandBounds);
		}
		SKRect? target = null;
		if (pointer is { } p && p.Y < HeightDip)
		{
			foreach (var item in _layout.Items)
				if (item.Bounds.Contains(p.X / _scale, p.Y / _scale)) { target = item.Bounds; break; }
		}
		_bar.StepMenuBar((float)Math.Clamp(now - _previousFrame, 0, 0.04), target, false, false, scene.Quick);
		_previousFrame = now;
		_bar.DrawMenuBar(canvas, scale, scene, _layout);
		if (_islandBounds.IsEmpty) return;
		_island.IslandBackdrop = backdrop;
		_island.MediaLevel = _island.ReduceMotion ? 0.42f : 0.42f + 0.34f * MathF.Sin((float)now * 2.3f);
		_island.DrawFrame(canvas, scale * _islandScale, _stageWidth, _panels, _media, _cover, default,
			PanelContent.Empty, scene.Now, now);
	}

	public void Dispose()
	{
		_island.Dispose();
		_bar.Dispose();
	}
}
