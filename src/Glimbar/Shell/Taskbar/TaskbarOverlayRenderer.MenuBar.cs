using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal enum MenuAction { Slot, Bluetooth }

internal readonly record struct MenuBarItem(TaskbarSlot Slot, SKRect Bounds, string Label,
	string? Text = null, MenuAction Action = MenuAction.Slot, string? Date = null);

internal sealed record MenuBarLayout(SKRect Strip, List<MenuBarItem> Items, int TrayCapacity, string? FirstFolded)
{
	internal bool SameTargets(MenuBarLayout previous)
	{
		if (Items.Count != previous.Items.Count) return false;
		for (int i = 0; i < Items.Count; i++)
		{
			var a = Items[i];
			var b = previous.Items[i];
			if (a.Slot != b.Slot || a.Action != b.Action || a.Bounds != b.Bounds || a.Label != b.Label) return false;
		}
		return true;
	}

	internal SKRect? FindOpener(MenuBarItem previous)
	{
		foreach (var item in Items)
			if (item.Action == previous.Action && item.Slot.Kind == previous.Slot.Kind && item.Slot.Index == previous.Slot.Index)
				return item.Bounds;
		return null;
	}

	internal const float Height = 32f;
	private const float IslandInset = 6.5f;

	internal static IslandMetrics? MetricsForIsland(bool notch, float gap, float relativeScale)
	{
		// Liquid Retina XDR: the camera housing meets the bezel and keeps its width during activities.
		if (notch) return IslandMetrics.Default with
		{
			IdleWidth = 185f, CompactWidth = 185f, IdleHeight = 32f, CompactHeight = 32f,
			TopOffset = 0f, NotchFlare = 5f
		};
		if (gap * relativeScale >= Height) return null;
		// PROLED XDR: the bare camera and the live capsule share the same center line.
		const float liveHeight = 33f;
		if (gap == IslandMetrics.Default.TopOffset)
			gap = MathF.Max(IslandInset, (Height / relativeScale - liveHeight) / 2f);
		return IslandMetrics.Default with
		{
			IdleWidth = 58f, IdleHeight = 31f, CompactWidth = 109f, CompactHeight = liveHeight, TopOffset = gap
		};
	}

	// Reserve the resting silhouette, never the current spring height or a transient HUD.
	internal static float HeightForIsland(CardPanelController panel, float relativeScale) =>
		panel.CompactOverride is { } island
			? MathF.Max(Height, (island.TopOffset + island.CompactHeight + (panel.IsNotchShape ? 1f : IslandInset)) * relativeScale)
			: Height;
}

public sealed partial class TaskbarOverlayRenderer
{
	private const float MenuTextInset = 8f;
	private const float MenuInputGlyphSpacing = TraySlotWidth;

	internal bool MenuNotificationsEnabled { get; set; } = true;
	internal string NotificationLabel
	{
		get
		{
			string label = GlimbarLocalization.Translate("Notifications");
			return ToastCount > 0 ? $"{label} ({ToastCount})" : label;
		}
	}
	internal bool MenuBluetoothOpen { get; set; }
	internal bool MenuBellOpen { get; set; }
	internal bool MenuMaximized { get; set; }
	internal bool MenuHighContrast { get; set; }
	internal static bool UsesMenuWallpaper(ThemePalette theme) => theme.Name is ThemePalette.DefaultSurfaceKey or "pureblack";
	internal bool MenuUsesWallpaper => UsesMenuWallpaper(Theme);
	internal bool MenuTransparent => !MenuHighContrast && MenuSettings?.MenuBarTransparent == true;
	internal AppSettings? MenuSettings { get; set; }
	private (uint Image, SKPointI Origin, float Scale, SKRectI Strip, float RenderScale, bool Native, int Blur) _menuSample;
	private SKImage? _menuFrost;
	private bool _lightLeft, _lightRight;
	private bool LightMenuSurface(bool left) => MenuMaximized && !MenuTransparent ? _lightLeft && _lightRight : left ? _lightLeft : _lightRight;

	// Use the same sampled strip and maximized-window tint as the opener's ink.
	internal ThemePalette MenuCardTheme(int screenX, AppSettings settings)
	{
		bool light = LightMenuSurface(screenX < _menuSample.Strip.MidX);
		string surface = settings.MenuBarGlassTone switch
		{
			"dark" => ThemePalette.DefaultSurfaceKey,
			"light" => "purewhite",
			_ => MenuUsesWallpaper && light ? "purewhite" : Theme.Name
		};
		return surface == Theme.Name ? Theme : ThemePalette.Resolve(surface, settings.Accent, settings.AccentCustom);
	}

	private void DrawMenuSurface(SKCanvas canvas, SKRect strip)
	{
		if (!MenuUsesWallpaper && !MenuTransparent)
		{
			_menuSample = default;
			_lightLeft = _lightRight = Theme.LightSurface;
			DrawBackdrop(canvas, GetTaskbarPath(strip, null, 0f), strip, strip);
			return;
		}
		if (MenuHighContrast || Backdrop is not { } wallpaper)
		{
			_menuSample = default;
			_lightLeft = _lightRight = MenuTransparent && Theme.LightSurface;
			if (!MenuTransparent)
				canvas.DrawRect(strip, Fill(Theme.Pill.WithAlpha(MenuHighContrast ? (byte)255 : (byte)168)));
			return;
		}

		var pixels = SKRectI.Create(ScreenOrigin.X, ScreenOrigin.Y, (int)MathF.Round(strip.Width * _renderScale),
			(int)MathF.Round(strip.Height * _renderScale));
		if (pixels.IsEmpty) return;
		var key = (wallpaper.Image.UniqueId, wallpaper.Origin, wallpaper.Scale, pixels, _renderScale,
			NativeGlassBackdrop, DisplayColorFilter.GlassBlurPercent);
		if (_menuSample != key)
		{
			var left = pixels;
			var right = pixels;
			left.Right = Math.Min(pixels.MidX, pixels.Left + (int)(180 * _renderScale));
			right.Left = Math.Max(pixels.MidX, pixels.Right - (int)(360 * _renderScale));
			_lightLeft = WallpaperGlassService.WithRegionLuminance(wallpaper, left).Luminance >= .53f;
			_lightRight = WallpaperGlassService.WithRegionLuminance(wallpaper, right).Luminance >= .53f;
			_menuFrost?.Dispose();
			_menuFrost = null;
			_menuSample = key;
		}
		if (MenuTransparent) return;
		if (MenuMaximized)
		{
			canvas.DrawRect(strip, Fill(_lightLeft && _lightRight ? SKColors.White.WithAlpha(124) : Theme.Pill.WithAlpha(156)));
			return;
		}
		_menuFrost ??= CreateMenuFrost(wallpaper, pixels);
		canvas.DrawImage(_menuFrost, strip, new SKSamplingOptions(SKFilterMode.Nearest));
	}

	// DWM supplies live blur. Only previews and systems without an underlay need a frozen strip.
	private SKImage CreateMenuFrost(GlassBackdrop wallpaper, SKRectI pixels)
	{
		using var surface = BackdropBlur.CreateSurface(pixels.Width, pixels.Height);
		var canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		if (!NativeGlassBackdrop)
		{
			float sigma = DisplayColorFilter.BlurLook.Sigma * _renderScale * 2f;
			using var blur = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
			using var paint = new SKPaint { ImageFilter = blur };
			var target = SKRect.Create(wallpaper.Origin.X - pixels.Left, wallpaper.Origin.Y - pixels.Top,
				wallpaper.Image.Width / wallpaper.Scale, wallpaper.Image.Height / wallpaper.Scale);
			canvas.DrawImage(wallpaper.Image, target, new SKSamplingOptions(SKFilterMode.Linear), paint);
		}

		// Blend through the centre rather than drawing a seam where the two ink colours meet.
		byte alpha = (byte)(21 + DisplayColorFilter.GlassBlurPercent / 10);
		SKColor Tint(bool light) => (light ? SKColors.White : SKColors.Black).WithAlpha(alpha);
		using var tint = SKShader.CreateLinearGradient(new(pixels.Width * .3f, 0), new(pixels.Width * .7f, 0),
			[Tint(_lightLeft), Tint(_lightRight)], SKShaderTileMode.Clamp);
		using var sheen = SKShader.CreateLinearGradient(new(0, 0), new(0, pixels.Height),
			[SKColors.White.WithAlpha(12), SKColors.White.WithAlpha(0)], SKShaderTileMode.Clamp);
		using var wash = new SKPaint { Shader = tint };
		canvas.DrawPaint(wash);
		wash.Shader = sheen;
		canvas.DrawPaint(wash);
		return surface.Snapshot();
	}

	private float MenuDateWidth(string date) => MathF.Ceiling(MeasureText(date, _labelFont)) + 7f;

	private bool ShowMenuBatteryLevel(QuickStatus status) => MenuSettings?.MenuBarBatteryPercent switch
	{
		"always" => true,
		"never" => false,
		_ => status.BatteryPercent <= 20 || status.Charging
	};

	// Reserve by digit count, not the advance of each new number.
	private float MenuBatteryWidth(QuickStatus status) => QuickGeometry.BatteryGlyph + 2f * QuickGeometry.Inset
		+ (ShowMenuBatteryLevel(status) ? QuickGeometry.BatteryLabelGap
			+ MathF.Ceiling(MeasureText(status.BatteryPercent switch { < 10 => "0%", < 100 => "00%", _ => "100%" }, _secondaryFont)) : 0f);

	internal MenuBarLayout BuildMenuBar(TaskbarScene scene, float width, float height, SKRect island, bool dragging = false)
	{
		var strip = SKRect.Create(width, height);
		bool compact = MenuSettings?.CompactMenuBar == true;
		bool showTray = !compact && MenuSettings?.MenuBarShowTray != false;
		var tray = showTray ? scene.Tray : Array.Empty<TrayIconState>();
		var items = new List<MenuBarItem>(compact ? 3 : 14 + tray.Count);
		bool split = island.IntersectsWith(strip);
		float left = 10f, right = width - 10f;
		float limit = split ? Math.Max(left, island.Right + 12f) : left + 48f;
		string T(string key) => GlimbarLocalization.Translate(key);
		void Right(TaskbarSlotKind kind, float w, string label, int index = -1, string? text = null, string? day = null, MenuAction action = MenuAction.Slot)
		{
			if (w <= 0 || right - w < limit) return;
			right -= w;
			items.Add(new(new(kind, w, index), SKRect.Create(right, 0, w, height), label, text, action, day));
		}

		string? time = null;
		float timeWidth = 0f;
		var culture = CultureInfo.CurrentCulture;
		if (!compact && MenuSettings?.MenuBarShowClock != false)
		{
			time = GetClockText(scene.Now, scene.ShowClockSeconds).Time;
			// Use a two-digit hour in either clock format, keeping the system separator and day period.
			string timeSample = scene.ShowClockSeconds ? ClockSampleWithSeconds()
				: scene.Now.Date.AddHours(scene.Now.Hour < 12 ? 10 : 22).ToString(_clock.Format, culture);
			timeWidth = MathF.Ceiling(MeasureText(timeSample, _labelFont)) + 2f * MenuTextInset;
		}
		const float centerWidth = 32f;
		float trayReserve = tray.Count > 0 ? TrayOverflowWidth : 0f;
		float minStatus = timeWidth + centerWidth + trayReserve;
		bool clockPlaced = false;
		// With the island near the far right, leave the clock at the edge and flow controls to its left.
		if (split && right - limit < minStatus && island.Left - 12f > left + 48f + minStatus)
		{
			clockPlaced = timeWidth > 0 && right - limit >= timeWidth;
			if (clockPlaced) Right(TaskbarSlotKind.Clock, timeWidth, T("Calendar"), text: time);
			right = island.Left - 12f;
			limit = left + 48f;
		}
		// Reserve by priority, then place right to left. The tray arrow must stay reachable when the island expands.
		float remaining = compact ? 0f : right - limit - centerWidth - trayReserve;
		float Reserve(float w)
		{
			if (remaining < w) return 0f;
			remaining -= w;
			return w;
		}
		float clockWidth = clockPlaced ? 0f : Reserve(timeWidth);
		float volumeWidth = MenuSettings?.MenuBarShowVolume != false ? Reserve(30f) : 0f;
		float networkWidth = MenuSettings?.MenuBarShowNetwork != false ? Reserve(TraySlotWidth) : 0f;
		float batteryWidth = MenuSettings?.MenuBarShowBattery != false && scene.Quick.HasBattery ? Reserve(MenuBatteryWidth(scene.Quick)) : 0f;
		float inputWidth = 0f;
		string? inputText = null;
		if (scene.Input is { } input)
		{
			if (!input.IsCompact) inputText = input.Region.Length == 0 ? input.Language : input.Language + " " + input.Region;
			inputWidth = Reserve(inputText == null ? TraySlotWidth + (input.InputMethod == "拼" ? MenuInputGlyphSpacing : 0f)
				: MathF.Max(TraySlotWidth, MathF.Ceiling(MeasureText(inputText, _labelFont)) + 2f * QuickGeometry.Inset));
		}
		float bluetoothWidth = MenuSettings?.MenuBarShowBluetooth != false && scene.Quick.BluetoothOn is bool on && (on || MenuBluetoothOpen)
			? Reserve(24f) : 0f;
		float bellWidth = MenuNotificationsEnabled && MenuSettings?.MenuBarShowNotifications != false && (ToastCount > 0 || scene.Quiet || MenuBellOpen)
			? Reserve(TraySlotWidth) : 0f;
		if (clockWidth > 0)
		{
			bool zh = culture.TwoLetterISOLanguageName == "zh";
			string? dateFormat = (MenuSettings?.MenuBarShowDate != false, MenuSettings?.MenuBarShowWeekday != false) switch
			{
				(true, true) => zh ? "M月d日 ddd" : "ddd MMM d",
				(true, false) => zh ? "M月d日" : "MMM d",
				(false, true) => "ddd",
				_ => null
			};
			string? date = dateFormat == null ? null : scene.Now.ToString(dateFormat, culture);
			float dateWidth = date == null ? 0f : MenuDateWidth(date);
			bool full = Reserve(dateWidth) > 0;
			Right(TaskbarSlotKind.Clock, clockWidth + (full ? dateWidth : 0), T("Calendar"), text: time, day: full ? date : null);
		}
		// Keep the group breathing room inside the IME target so crossing it never drops hover.
		if (inputWidth > 0) inputWidth += Reserve(8f);
		Right(TaskbarSlotKind.Quick, centerWidth, T("Control Center"));
		Right(TaskbarSlotKind.Bell, bellWidth, NotificationLabel);
		Right(TaskbarSlotKind.Quick, batteryWidth, T("Battery"), (int)QuickPart.Battery);
		Right(TaskbarSlotKind.Quick, volumeWidth, T("Sound"), (int)QuickPart.Volume);
		Right(TaskbarSlotKind.Quick, bluetoothWidth, T("Bluetooth"), action: MenuAction.Bluetooth);
		Right(TaskbarSlotKind.Quick, networkWidth, T("Network"), (int)QuickPart.Network);
		Right(TaskbarSlotKind.Input, inputWidth, T("Input language"), text: inputText);

		int shown = 0;
		foreach (var icon in tray) if (icon.Shown) shown++;
		int cap = MenuSettings?.MenuBarTrayLimit ?? -1;
		if (cap < 0) cap = int.MaxValue;
		bool more = showTray && (dragging || shown != tray.Count || shown > cap || shown * TraySlotWidth > right - limit);
		int capacity = Math.Clamp((int)((right - limit - (more ? TrayOverflowWidth : 0)) / TraySlotWidth), 0, cap);
		int visible = Math.Min(shown, capacity);
		string? firstFolded = null;
		int first = items.Count;
		for (int i = 0; i < tray.Count; i++)
		{
			var icon = tray[i];
			if (!icon.Shown) continue;
			if (visible == 0) { firstFolded = icon.Id; break; }
			float x = right - visible-- * TraySlotWidth;
			items.Add(new(new(TaskbarSlotKind.Tray, TraySlotWidth, i, icon.Id), SKRect.Create(x, 0, TraySlotWidth, height), icon.Title));
		}
		right -= (items.Count - first) * TraySlotWidth;
		if (more) Right(TaskbarSlotKind.TrayMore, TrayOverflowWidth, T("Show hidden icons"));
		if (!compact && scene.Extras.Timer is { } timer)
			Right(TaskbarSlotKind.Extra, MathF.Ceiling(TimerIconSize + TimerTextGap + MeasureText(timer, _timerFont) + 2f * TimerInset), T("Focus timer"), 1);
		if (!compact && scene.Extras.HasMusic) Right(TaskbarSlotKind.Extra, TraySlotWidth, T("Media controls"), 0);

		float end = split ? Math.Min(island.Left - 12f, right - 12f) : right - 12f;
		const float command = 32f;
		if (split && end - left < command && right - limit >= 48f) { left = limit; end = right - 12f; }
		var layout = new MenuBarLayout(strip, items, capacity, firstFolded);
		if (end - left < command) return layout;
		items.Add(new(new(TaskbarSlotKind.Start, command), SKRect.Create(left, 0, command, height), T("Start")));
		if (MenuSettings?.MenuBarShowAppName == false) return layout;
		left += command;
		float room = MathF.Floor(end - left - 2f * MenuTextInset);
		for (int i = 0; room >= 32f && i < scene.Apps.Count; i++)
		{
			var app = scene.Apps[i];
			if (!app.IsActive || string.IsNullOrWhiteSpace(app.Name)) continue;
			string title = _textShaper.Ellipsize(app.Name, _labelFont, MathF.Min(164f, room));
			float w = MathF.Ceiling(MeasureText(title, _labelFont)) + 2f * MenuTextInset;
			items.Add(new(new(TaskbarSlotKind.App, w, i, app.AppKey), SKRect.Create(left, 0, w, height), app.Name, title));
			break;
		}
		return layout;
	}

	private readonly SpringState _menuCenter = new(SpringSpec.MenuBar);
	private readonly SpringState _menuWidth = new(SpringSpec.MenuBar);
	private readonly SpringState _menuLight = new(SpringSpec.Fade);
	internal bool MenuAnimating => !_menuCenter.IsSettled || !_menuWidth.IsSettled || !_menuLight.IsSettled ||
		TrayChevronAnimating || VolumeGlyphAnimating;

	internal bool StepMenuBar(float dt, SKRect? target, bool pressed, bool trayOpen, QuickStatus status)
	{
		if (target is { } rect)
		{
			if (_menuLight.Position <= 0 || Math.Abs(_menuCenter.Position - rect.MidX) > 240f)
			{
				_menuCenter.SnapTo(rect.MidX);
				_menuWidth.SnapTo(rect.Width * .72f);
			}
			_menuCenter.SetTarget(rect.MidX);
			_menuWidth.SetTarget(rect.Width - (pressed ? 6f : 2f));
		}
		else _menuWidth.SetTarget(0f);
		_menuLight.SetTarget(target == null ? 0f : pressed ? 18f : 30f);
		bool changed = MenuAnimating;
		float delta = ReduceMotion ? 1f : dt;
		_menuCenter.Step(delta);
		_menuWidth.Step(delta);
		_menuLight.Step(delta);
		SetVolumeGlyphTarget(status.Volume, status.Muted);
		return changed | AdvanceVolumeGlyphAnimation(dt) | AdvanceTrayChevronAnimation(dt, trayOpen);
	}

	internal void DrawMenuBar(SKCanvas canvas, float scale, TaskbarScene scene, MenuBarLayout layout, TaskbarPointer pointer = default)
	{
		using var state = new CanvasState(canvas);
		canvas.Scale(scale);
		_renderScale = scale;
		_lightSurface = Theme.LightSurface;
		_hasChroma = Theme.Chroma != null;
		var strip = layout.Strip;
		canvas.ClipRect(strip);
		DrawMenuSurface(canvas, strip);
		if (_menuLight.Position > 0f && _menuWidth.Position > 0f)
		{
			float h = Math.Min(30f, strip.Height - 6f), w = _menuWidth.Position;
			_lightSurface = LightMenuSurface(_menuCenter.Position < strip.MidX);
			DrawSlotHighlight(canvas, SKRect.Create(_menuCenter.Position - w / 2f, strip.MidY - h / 2f, w, h), (byte)_menuLight.Position);
		}
		foreach (var item in layout.Items)
		{
			var b = item.Bounds;
			_lightSurface = LightMenuSurface(b.MidX < strip.MidX);
			var slot = item.Slot;
			if (item.Text != null)
			{
				float baseline = SnapToPixel(b.MidY + _labelFont.Size * .36f, scale);
				if (item.Date != null)
				{
					DrawText(canvas, item.Date, b.Left + MenuTextInset, baseline, _labelFont,
						MenuHighContrast ? PrimaryColor : PrimaryColor.WithAlpha(210), SKTextAlign.Left);
					b.Left += MenuDateWidth(item.Date);
				}
				DrawText(canvas, item.Text, b.MidX, baseline, _labelFont, PrimaryColor);
			}
			else if (item.Action == MenuAction.Bluetooth)
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bluetooth, b.MidX, b.MidY, 16f, scene.Quick.BluetoothOn == true ? StatusColor : SecondaryColor);
			else if (slot.Kind == TaskbarSlotKind.Quick)
			{
				switch ((QuickPart)slot.Index)
				{
					case QuickPart.Network:
						DrawNetworkStatus(canvas, b.MidX, b.MidY, scene.Quick.Network, scene.Quick.Network.Kind == NetworkKind.None ? SecondaryColor : StatusColor);
						break;
					case QuickPart.Volume:
						DrawVolumeStatus(canvas, b.MidX, b.MidY, scene.Quick.Volume, scene.Quick.Muted);
						break;
					case QuickPart.Battery:
						DrawBatteryStatus(canvas, b, scene.Quick);
						break;
					default:
						DrawControlCenter(canvas, b.MidX, b.MidY);
						break;
				}
			}
			else if (slot.Kind != TaskbarSlotKind.Tray || slot.Key != pointer.DraggedTrayKey)
				DrawSlotContent(canvas, slot, b, scene, 1f);
		}
		if (pointer.TrayInsertX is float x) canvas.DrawRoundRect(x - 1.25f, strip.MidY - 12f, 2.5f, 24f, 1.25f, 1.25f, Fill(Theme.Accent));
		DrawTrayDragGhost(canvas, scene, pointer);
	}

	private void DrawControlCenter(SKCanvas canvas, float x, float y)
	{
		// Two opposed switches, distinct from the settings gear inside the panel.
		PrepareStatusStroke(StatusColor);
		for (int side = -1; side <= 1; side += 2)
		{
			float cy = y + side * 4f;
			canvas.DrawRoundRect(x - 7f, cy - 2.75f, 14f, 5.5f, 2.75f, 2.75f, _strokePaint);
			canvas.DrawCircle(x + side * 4f, cy, 1.15f, Fill(StatusColor));
		}
	}
}
