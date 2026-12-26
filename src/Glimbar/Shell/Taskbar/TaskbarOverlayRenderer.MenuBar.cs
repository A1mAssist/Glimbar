using System;
using System.Collections.Generic;
using System.Globalization;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal enum MenuAction { Slot, Glimbar, TaskView, Bluetooth }

internal readonly record struct MenuBarItem(TaskbarSlot Slot, SKRect Bounds, string Label,
	string? Text = null, MenuAction Action = MenuAction.Slot, string? Date = null);

internal sealed record MenuBarLayout(SKRect Strip, List<MenuBarItem> Items)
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
	private const float Inset = 2f;

	internal static IslandMetrics? MetricsForIsland(bool notch, float gap, float relativeScale)
	{
		if (!notch && gap * relativeScale >= Height) return null;
		float height = Height - (notch ? Inset : 2f * Inset);
		if (notch) gap = 0f;
		else if (gap == IslandMetrics.Default.TopOffset)
			gap = MathF.Max(Inset, (Height / relativeScale - height) / 2f);
		return IslandMetrics.Default with
		{
			IdleHeight = height, CompactHeight = height, CompactWidth = IslandMetrics.Default.IdleWidth,
			CompactArtSize = height - 8f, TopOffset = gap
		};
	}

	// Reserve the resting silhouette, never the current spring height or a transient HUD.
	internal static float HeightForIsland(CardPanelController panel, float relativeScale) =>
		panel.CompactOverride is { } island
			? MathF.Max(Height, (island.TopOffset + island.CompactHeight + Inset) * relativeScale)
			: Height;
}

public sealed partial class TaskbarOverlayRenderer
{
	private const float MenuTextInset = 8f;
	private const float MenuInputGlyphSpacing = 16f;
	private const float MenuAppIcon = 18f;

	// Glimbar already has its mark at the leading edge, including in the settings preview.
	private static float MenuAppLead(TaskbarApp app) =>
		app.LaunchPath != null && string.Equals(app.LaunchPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ? 0f : MenuAppIcon + 7f;

	internal bool MenuNotificationsEnabled { get; set; } = true;

	private float MenuDateWidth(string date) => MathF.Ceiling(MeasureText(date, _labelFont)) + 10f;

	// Reserve by digit count, not the advance of each new number.
	private float MenuBatteryWidth(int percent) => QuickGeometry.BatteryGlyph + QuickGeometry.BatteryLabelGap
		+ MathF.Ceiling(MeasureText(percent switch { < 10 => "0%", < 100 => "00%", _ => "100%" }, _secondaryFont))
		+ 2f * QuickGeometry.Inset;

	private float MenuBellWidth() => ToastCount <= 0 ? 26f
		: 30f + MathF.Ceiling(NotificationBadgeWidth(ToastCount switch { < 10 => "0", < 100 => "00", _ => "99+" }));

	internal MenuBarLayout BuildMenuBar(TaskbarScene scene, float width, float height, SKRect island, bool dragging = false)
	{
		var strip = SKRect.Create(width, height);
		var items = new List<MenuBarItem>(14 + scene.Tray.Count);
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

		string time = GetClockText(scene.Now, scene.ShowClockSeconds).Time;
		var culture = CultureInfo.CurrentCulture;
		string date = scene.Now.ToString(culture.TwoLetterISOLanguageName == "zh" ? "M月d日 ddd" : "ddd MMM d", culture);
		// Use a two-digit hour in either clock format, keeping the system separator and day period.
		string timeSample = scene.ShowClockSeconds ? ClockSampleWithSeconds()
			: scene.Now.Date.AddHours(scene.Now.Hour < 12 ? 10 : 22).ToString(_clock.Format, culture);
		float timeWidth = MathF.Ceiling(MeasureText(timeSample, _initialFont)) + 2f * MenuTextInset;
		float dateWidth = MenuDateWidth(date);
		const float centerWidth = 30f;
		float trayReserve = scene.Tray.Count > 0 ? TrayOverflowWidth : 0f;
		float minStatus = timeWidth + centerWidth + trayReserve;
		bool clockPlaced = false;
		// With the island near the far right, leave the clock at the edge and flow controls to its left.
		if (split && right - limit < minStatus && island.Left - 12f > left + 48f + minStatus)
		{
			clockPlaced = right - limit >= timeWidth;
			if (clockPlaced) Right(TaskbarSlotKind.Clock, timeWidth, T("Calendar"), text: time);
			right = island.Left - 12f;
			limit = left + 48f;
		}
		// Reserve by priority, then place right to left. The tray arrow must stay reachable when the island expands.
		float remaining = right - limit - centerWidth - trayReserve;
		float Reserve(float w)
		{
			if (remaining < w) return 0f;
			remaining -= w;
			return w;
		}
		float clockWidth = clockPlaced ? 0f : Reserve(timeWidth);
		float volumeWidth = Reserve(30f);
		float networkWidth = Reserve(TraySlotWidth);
		float batteryWidth = scene.Quick.HasBattery ? Reserve(MenuBatteryWidth(scene.Quick.BatteryPercent)) : 0f;
		float inputWidth = 0f;
		string? inputText = null;
		if (scene.Input is { } input)
		{
			if (!input.IsCompact) inputText = input.Region.Length == 0 ? input.Language : input.Language + " " + input.Region;
			inputWidth = Reserve(inputText == null ? TraySlotWidth + (input.InputMethod == "拼" ? MenuInputGlyphSpacing : 0f)
				: MathF.Max(TraySlotWidth, MathF.Ceiling(MeasureText(inputText, _labelFont)) + 2f * QuickGeometry.Inset));
		}
		float bluetoothWidth = scene.Quick.BluetoothOn.HasValue ? Reserve(24f) : 0f;
		float bellWidth = MenuNotificationsEnabled ? Reserve(MenuBellWidth()) : 0f;
		if (clockWidth > 0)
		{
			bool full = remaining >= dateWidth;
			Right(TaskbarSlotKind.Clock, clockWidth + (full ? dateWidth : 0), T("Calendar"), text: time, day: full ? date : null);
		}
		Right(TaskbarSlotKind.Quick, centerWidth, T("Control Center"));
		Right(TaskbarSlotKind.Bell, bellWidth, T("Notifications"));
		Right(TaskbarSlotKind.Quick, batteryWidth, T("Battery"), (int)QuickPart.Battery);
		Right(TaskbarSlotKind.Quick, volumeWidth, T("Sound"), (int)QuickPart.Volume);
		Right(TaskbarSlotKind.Quick, bluetoothWidth, T("Bluetooth"), action: MenuAction.Bluetooth);
		Right(TaskbarSlotKind.Quick, networkWidth, T("Network"), (int)QuickPart.Network);
		Right(TaskbarSlotKind.Input, inputWidth, T("Input language"), text: inputText);

		int shown = 0;
		foreach (var icon in scene.Tray) if (icon.Shown) shown++;
		bool more = dragging || shown != scene.Tray.Count || shown * TraySlotWidth > right - limit;
		int visible = Math.Min(shown, Math.Max(0, (int)((right - limit - (more ? TrayOverflowWidth : 0)) / TraySlotWidth)));
		int first = items.Count;
		for (int i = 0; i < scene.Tray.Count && visible > 0; i++)
		{
			var icon = scene.Tray[i];
			if (!icon.Shown) continue;
			float x = right - visible-- * TraySlotWidth;
			items.Add(new(new(TaskbarSlotKind.Tray, TraySlotWidth, i, icon.Id), SKRect.Create(x, 0, TraySlotWidth, height), icon.Title));
		}
		right -= (items.Count - first) * TraySlotWidth;
		if (more) Right(TaskbarSlotKind.TrayMore, TrayOverflowWidth, T("Show hidden icons"));
		if (scene.Extras.Timer is { } timer)
			Right(TaskbarSlotKind.Extra, MathF.Ceiling(TimerIconSize + TimerTextGap + MeasureText(timer, _timerFont) + 2f * TimerInset), T("Focus timer"), 1);
		if (scene.Extras.HasMusic) Right(TaskbarSlotKind.Extra, TraySlotWidth, T("Media controls"), 0);

		float end = split ? Math.Min(island.Left - 12f, right - 12f) : right - 12f;
		// Launch targets must not move when the foreground application changes.
		const float command = 32f;
		if (split && end - left < command && right - limit >= 48f) { left = limit; end = right - 12f; }
		void Left(TaskbarSlotKind kind, string label, MenuAction action = MenuAction.Slot)
		{
			if (end - left < command) return;
			items.Add(new(new(kind, command), SKRect.Create(left, 0, command, height), label, Action: action));
			left += command;
		}
		if (end - left >= 2 * command) Left(TaskbarSlotKind.Start, "Glimbar", MenuAction.Glimbar);
		Left(TaskbarSlotKind.Start, T("Start"));
		if (scene.ShowLaunchpad) Left(TaskbarSlotKind.Launchpad, T("Launchpad"));
		Left(TaskbarSlotKind.Desktop, T("Task view"), MenuAction.TaskView);
		Left(TaskbarSlotKind.Desktop, T("Show desktop"));
		left += 10f;
		float room = MathF.Floor(end - left - 2f * MenuTextInset);
		for (int i = 0; room >= 32f && i < scene.Apps.Count; i++)
		{
			var app = scene.Apps[i];
			if (!app.IsActive) continue;
			float lead = MenuAppLead(app);
			if (room - lead < 32f) break;
			string title = _textShaper.Ellipsize(app.Name, _labelFont, MathF.Min(164f, room - lead));
			float w = lead + MathF.Ceiling(MeasureText(title, _labelFont)) + 2f * MenuTextInset;
			items.Add(new(new(TaskbarSlotKind.App, w, i, app.AppKey), SKRect.Create(left, 0, w, height), app.Name, title));
			break;
		}
		return new(strip, items);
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
		var outline = GetTaskbarPath(strip, null, 0f);
		DrawBackdrop(canvas, outline, strip, strip);
		DrawOutline(canvas, outline, strip, scale);
		canvas.ClipPath(outline, antialias: true);
		if (_menuLight.Position > 0f && _menuWidth.Position > 0f)
		{
			float h = Math.Min(30f, strip.Height - 6f), w = _menuWidth.Position;
			DrawSlotHighlight(canvas, SKRect.Create(_menuCenter.Position - w / 2f, strip.MidY - h / 2f, w, h), (byte)_menuLight.Position);
		}
		foreach (var item in layout.Items)
		{
			var b = item.Bounds;
			var slot = item.Slot;
			if (item.Text != null)
			{
				var font = slot.Kind == TaskbarSlotKind.Clock ? _initialFont : _labelFont;
				if (slot.Kind == TaskbarSlotKind.App)
				{
					DrawDivider(canvas, SKRect.Create(b.Left - 10f, b.Top, 10f, b.Height));
					var app = scene.Apps[slot.Index];
					float lead = MenuAppLead(app);
					if (lead > 0f)
					{
						var icon = SKRect.Create(b.Left + MenuTextInset, b.MidY - MenuAppIcon / 2f, MenuAppIcon, MenuAppIcon);
						DrawAppIcon(canvas, SnapIconBounds(icon), app, scene, enlarged: false, flashing: false);
						b.Left += lead;
					}
				}
				if (item.Date != null)
				{
					DrawText(canvas, item.Date, b.Left + MenuTextInset, SnapToPixel(b.MidY + _labelFont.Size * .36f, scale), _labelFont, SecondaryColor, SKTextAlign.Left);
					b.Left += MenuDateWidth(item.Date);
				}
				DrawText(canvas, item.Text, b.MidX, SnapToPixel(b.MidY + font.Size * .36f, scale), font, PrimaryColor);
			}
			else if (item.Action == MenuAction.Glimbar)
			{
				if (HudPainter.WelcomeLogo.Value is { } logo)
					DrawIconImage(canvas, IconSizes.Fit(logo, (int)MathF.Round(24f * scale)), SnapIconBounds(SKRect.Create(b.MidX - 12f, b.MidY - 12f, 24f, 24f)));
				else
					IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Island, b.MidX, b.MidY, 24f, PrimaryColor);
			}
			else if (item.Action == MenuAction.TaskView)
			{
				PrepareStatusStroke(SecondaryColor);
				canvas.DrawRoundRect(b.MidX - 7.5f, b.MidY - 6.5f, 11f, 9f, 1.8f, 1.8f, _strokePaint);
				canvas.DrawRoundRect(b.MidX - 4f, b.MidY - 3f, 12f, 10f, 2f, 2f, Fill(PrimaryColor));
			}
			else if (slot.Kind == TaskbarSlotKind.Desktop)
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Monitor, b.MidX, b.MidY, 19f, PrimaryColor);
			else if (item.Action == MenuAction.Bluetooth)
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bluetooth, b.MidX, b.MidY, 17f, scene.Quick.BluetoothOn == true ? StatusColor : SecondaryColor);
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
		_strokePaint.StrokeWidth = 1.4f;
		for (int side = -1; side <= 1; side += 2)
		{
			float cy = y + side * 4.2f;
			canvas.DrawRoundRect(x - 7.5f, cy - 2.7f, 15f, 5.4f, 2.7f, 2.7f, _strokePaint);
			canvas.DrawCircle(x + side * 4.6f, cy, 1.3f, Fill(StatusColor));
		}
	}
}
