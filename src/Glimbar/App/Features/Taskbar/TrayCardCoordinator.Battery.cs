using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App.Features.Connectivity;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	internal void BuildBattery(PowerCoordinator power)
	{
		power.RefreshModeText();
		var update = BatteryControls(power.SelectPowerMode);
		void Refresh() => update(power.Snapshot, power.BatteryDetail, power.PowerModeText);
		Refresh();
		power.Changed += Refresh;
		Released += () => power.Changed -= Refresh;
	}

	internal Action<PowerSnapshot, string, string> BatteryControls(Action<int> select)
	{
		var percent = Label("", 14, true);
		percent.Foreground = Accent;
		var glyph = new Image { Width = 22, Height = 22 };
		Heading(glyph, L("电池", "Battery"), percent);
		var detail = Label("");
		detail.Margin = new Thickness(10, 0, 8, 5);
		Body.Children.Add(detail);
		Body.Children.Add(Separator());
		var title = Label(GlimbarLocalization.Translate("Power modes"), 12);
		title.Margin = new Thickness(9, 3, 0, 5);
		Body.Children.Add(title);
		Body.Children.Add(Scroll);
		Body.Children.Add(Separator());
		Footer(GlimbarIcon.Settings, GlimbarLocalization.Translate("Power & battery settings"),
			() => Settings(QuickPartLayout.GetContextMenuUri(QuickPart.Battery)));
		string? mode = null;
		(int Level, bool Powered)? shown = null;
		return (snapshot, estimate, selected) =>
		{
			int level = snapshot.PercentKnown ? Math.Clamp(snapshot.Percent, 0, 100) : -1;
			bool powered = snapshot.OnAc || snapshot.IsCharging;
			if (shown != (level, powered))
			{
				glyph.Source = BatteryImage(level, powered);
				percent.Text = level >= 0 ? level + "%" : "—";
				shown = (level, powered);
			}
			detail.Text = snapshot.IsCharging ? L("正在充电", "Charging") : snapshot.OnAc ? L("已接通电源", "Plugged in")
				: L("正在使用电池", "On battery") + (estimate.Length > 0 ? "  ·  " + estimate : "");
			if (mode == selected) return;
			mode = selected;
			List.Children.Clear();
			if (mode.Length == 0)
			{
				List.Children.Add(Label(GlimbarLocalization.Translate("Power mode unavailable")));
				return;
			}
			for (int i = 0; i < PowerModeService.ModeOptions.Length; i++)
			{
				int index = i;
				string name = PowerModeService.ModeOptions[i].Name;
				bool active = name == (mode == "Better performance" ? "Balanced" : mode);
				var icon = i switch { 0 => GlimbarIcon.BatterySaver, 1 => GlimbarIcon.Sliders, _ => GlimbarIcon.Zap };
				Choice(icon, GlimbarLocalization.Translate(name), active, () => select(index));
			}
		};
	}

	private BitmapSource BatteryImage(int level, bool powered)
	{
		const int size = 66;
		using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var canvas = new SKCanvas(bitmap);
		using var fill = new SKPaint { IsAntialias = true };
		using var stroke = new SKPaint();
		var ink = ((SolidColorBrush)Theme.PrimaryTextBrush).Color;
		var outline = BatteryGlyphPainter.StatusInk(level, powered, Theme.LightSurface, new SKColor(ink.R, ink.G, ink.B));
		var surface = Theme.GetSurfaceColor();
		canvas.Clear(SKColors.Transparent);
		BatteryGlyphPainter.Draw(canvas, new(28.5f, 33), 3, level, powered, outline, BatteryGlyphPainter.ChargeFill,
			new SKColor(surface.R, surface.G, surface.B), fill, stroke);
		return BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
	}
}
