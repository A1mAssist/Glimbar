using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TourStageRenderer
{
	private const float FeatureDesignWidth = 1000f;
	private const float FeatureDesignHeight = 580f;
	private List<FeatureDemoApp>? _featureApps;

	private enum FeatureGlyph
	{
		None, Files, Music, Photos, Camera, Terminal, Calculator, Settings, Weather, Clock,
		Downloads, Videos, Search, Widgets, Browser, Messages, Calendar
	}

	private readonly record struct FeatureDemoApp(string Name, SKImage? Icon, SKColor Tint, FeatureGlyph Glyph = FeatureGlyph.None);

	private static readonly SKColor[] FeatureTints =
	[
		new(86, 132, 255), new(255, 138, 96), new(72, 194, 144), new(240, 170, 74), new(157, 126, 255),
		new(238, 111, 151), new(69, 169, 208), new(201, 127, 92), new(106, 169, 104)
	];

	private bool IsFeatureScene => _kind is TourArtworkKind.Launchpad or TourArtworkKind.TaskView;

	private SKColor AccentTextColor()
	{
		var rgb = _theme.Palette.AsText;
		return new SKColor(rgb.R, rgb.G, rgb.B, 255);
	}

	private SKRect GetFeatureSceneBounds()
	{
		float margin = Math.Clamp(MathF.Min(_widthDip, _heightDip) * 0.03f, 12f, 28f);
		const float gap = 20f;
		float maxWidth = MathF.Max(320f, _widthDip - margin * 2f);
		float maxHeight = MathF.Max(240f, _heightDip - margin * 2f - _cardHeight - gap);
		float scale = MathF.Min(1.25f, MathF.Min(maxWidth / FeatureDesignWidth, maxHeight / FeatureDesignHeight));
		float width = FeatureDesignWidth * scale;
		float height = FeatureDesignHeight * scale;
		float groupHeight = height + gap + _cardHeight;
		float top = MathF.Max(margin, (_heightDip - groupHeight) * 0.5f);
		return SKRect.Create((_widthDip - width) * 0.5f, top, width, height);
	}

	private void DrawFeatureScene(SKCanvas canvas, double now)
	{
		SKRect panel = GetFeatureSceneBounds();
		float scale = panel.Width / FeatureDesignWidth;
		canvas.Save();
		canvas.Translate(panel.Left * _dpiScale, panel.Top * _dpiScale);
		canvas.Scale(_dpiScale * scale);
		var design = SKRect.Create(0f, 0f, FeatureDesignWidth, FeatureDesignHeight);
		canvas.Save();
		using (var clip = new SKRoundRect(design, 28f))
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
		DrawFeatureBackdrop(canvas, design);
		if (_kind == TourArtworkKind.Launchpad)
			DrawLaunchpadShowcase(canvas, now);
		else
			DrawTaskViewShowcase(canvas, now);
		canvas.Restore();
		StrokeRect(canvas, design, 28f, _theme.LightSurface ? new SKColor(0, 0, 0, 45) : new SKColor(255, 255, 255, 40), 1.4f);
		canvas.Restore();
	}

	private void DrawFeatureBackdrop(SKCanvas canvas, SKRect design)
	{
		bool light = _theme.LightSurface;
		SKColor accent = _theme.Accent;
		SKColor top = light ? new SKColor(248, 247, 253) : new SKColor(39, 42, 60);
		SKColor bottom = light ? new SKColor(225, 228, 243) : new SKColor(12, 14, 23);
		using (var baseShader = SKShader.CreateLinearGradient(new SKPoint(0f, 0f),
			new SKPoint(FeatureDesignWidth, FeatureDesignHeight), new[] { top, bottom }, SKShaderTileMode.Clamp))
		using (var basePaint = new SKPaint { IsAntialias = true, Shader = baseShader })
			canvas.DrawRect(design, basePaint);

		var glowCenter = _kind == TourArtworkKind.Launchpad ? new SKPoint(800f, 10f) : new SKPoint(500f, -150f);
		float glowRadius = _kind == TourArtworkKind.Launchpad ? 620f : 640f;
		using (var glow = SKShader.CreateRadialGradient(glowCenter, glowRadius,
			new[] { accent.WithAlpha((byte)(light ? 95 : 120)), accent.WithAlpha(0) }, SKShaderTileMode.Clamp))
		using (var glowPaint = new SKPaint { IsAntialias = true, Shader = glow })
			canvas.DrawRect(design, glowPaint);

		using (var second = SKShader.CreateRadialGradient(new SKPoint(100f, 620f), 540f,
			new[] { accent.WithAlpha((byte)(light ? 40 : 48)), accent.WithAlpha(0) }, SKShaderTileMode.Clamp))
		using (var secondPaint = new SKPaint { IsAntialias = true, Shader = second })
			canvas.DrawRect(design, secondPaint);

		byte overlayAlpha = _kind == TourArtworkKind.TaskView
			? (byte)(light ? 188 : 208)
			: (byte)(light ? 105 : 110);
		FillRect(canvas, design, 0f, _surfaceColor.WithAlpha(overlayAlpha));
	}

	private void DrawLaunchpadShowcase(SKCanvas canvas, double now)
	{
		bool light = _theme.LightSurface;
		SKColor ink = _primaryTextColor;
		SKColor sub = _secondaryTextColor;
		SKColor accent = _theme.Accent;
		SKColor accentText = AccentTextColor();
		float pulse = 0.5f + 0.5f * MathF.Sin((float)now * 2.2f);

		SKRect search = SKRect.Create(302f, 30f, 396f, 44f);
		FillRect(canvas, search, 22f, light ? new SKColor(255, 255, 255, 220) : new SKColor(255, 255, 255, 22));
		StrokeRect(canvas, search, 22f, accent.WithAlpha((byte)(150 + pulse * 70f)), 1.5f);
		StrokeRect(canvas, SKRect.Create(318f, 44f, 12.5f, 12.5f), 6.25f, ink.WithAlpha(210), 1.8f);
		canvas.DrawLine(328.5f, 54.5f, 334f, 60f, SetStroke(ink.WithAlpha(210), 1.8f));
		string searchLabel = GlimbarLocalization.Translate("Search apps");
		DrawText(canvas, searchLabel, 348f, BaselineForTop(search.Top, search.Height, 14.5f, SKFontStyleWeight.Medium),
			14.5f, SKFontStyleWeight.Medium, sub.WithAlpha(light ? (byte)200 : (byte)190));
		float caretX = 348f + MeasureText(searchLabel, 14.5f, SKFontStyleWeight.Medium) + 4f;
		canvas.DrawLine(caretX, search.MidY - 9f, caretX, search.MidY + 9f,
			SetStroke(accent.WithAlpha((byte)(110 + pulse * 130f)), 1.8f));

		var apps = FeatureApps();
		const float gridLeft = 80f, gridTop = 108f, cellWidth = 168f, cellHeight = 132f;
		for (int i = 0; i < 15; i++)
		{
			int column = i % 5, row = i / 5;
			float cellX = gridLeft + column * cellWidth;
			float cellY = gridTop + row * cellHeight;
			bool selected = i == 1;
			SKRect plate = SKRect.Create(cellX + 12f, cellY, cellWidth - 24f, 122f);
			if (selected)
			{
				FillRect(canvas, plate, 19f, accent.WithAlpha((byte)(24 + pulse * 14f)));
				StrokeRect(canvas, plate, 19f, accent.WithAlpha((byte)(190 + pulse * 55f)), 1.6f);
			}
			SKRect iconRect = SKRect.Create(cellX + cellWidth * 0.5f - 29f, cellY + 11f, 58f, 58f);
			string label;
			if (i == 14)
			{
				DrawFolderIcon(canvas, iconRect, apps);
				label = GlimbarLocalization.Translate("Tools");
			}
			else
			{
				FeatureDemoApp app = apps[i % apps.Count];
				DrawFeatureAppIcon(canvas, iconRect, app);
				label = app.Name;
			}
			string fitted = FitText(label, 13.5f, SKFontStyleWeight.Medium, cellWidth - 24f);
			DrawCenteredText(canvas, fitted, cellX + cellWidth * 0.5f,
				BaselineForTop(cellY + 80f, 26f, 14f, SKFontStyleWeight.Medium), 14f, SKFontStyleWeight.Medium,
				selected ? accentText : ink.WithAlpha(light ? (byte)230 : (byte)225));
		}

		// Page dots.
		FillRect(canvas, SKRect.Create(484f, 536f, 20f, 6f), 3f, accent.WithAlpha(235));
		FillRect(canvas, SKRect.Create(510f, 536f, 6f, 6f), 3f, sub.WithAlpha(light ? (byte)90 : (byte)115));

		// Add app button.
		string addLabel = GlimbarLocalization.Translate("Add app");
		float labelWidth = MeasureText(addLabel, 13f, SKFontStyleWeight.Medium);
		SKRect add = SKRect.Create(1000f - 26f - (30f + labelWidth + 16f), 580f - 26f - 34f, 30f + labelWidth + 16f, 34f);
		FillRect(canvas, add, 17f, light ? new SKColor(255, 255, 255, 190) : new SKColor(255, 255, 255, 24));
		StrokeRect(canvas, add, 17f, ink.WithAlpha(light ? (byte)36 : (byte)38), 1f);
		float plusX = add.Left + 16f, plusY = add.MidY;
		var plusPaint = SetStroke(ink.WithAlpha(230), 1.6f);
		canvas.DrawLine(plusX - 4.5f, plusY, plusX + 4.5f, plusY, plusPaint);
		canvas.DrawLine(plusX, plusY - 4.5f, plusX, plusY + 4.5f, plusPaint);
		DrawText(canvas, addLabel, add.Left + 28f, BaselineForTop(add.Top, add.Height, 13f, SKFontStyleWeight.Medium),
			13f, SKFontStyleWeight.Medium, ink.WithAlpha(225));
	}

	private void DrawTaskViewShowcase(SKCanvas canvas, double now)
	{
		bool light = _theme.LightSurface;
		SKColor ink = _primaryTextColor;
		SKColor sub = _secondaryTextColor;
		SKColor accent = _theme.Accent;
		SKColor accentText = AccentTextColor();
		float pulse = 0.5f + 0.5f * MathF.Sin((float)now * 2.4f);

		// Header: product mark and title.
		for (int i = 0; i < 4; i++)
			FillRect(canvas, SKRect.Create(28f + (i % 2) * 9f, 28f + (i / 2) * 9f, 7f, 7f), 2f, accent.WithAlpha(235));
		DrawText(canvas, GlimbarLocalization.Translate("Task view"), 58f,
			BaselineForTop(23f, 32f, 17f, SKFontStyleWeight.SemiBold), 17f, SKFontStyleWeight.SemiBold, ink);

		// Desktop chips, centered.
		string[] desktops = Enumerable.Range(1, 3)
			.Select(number => GlimbarLocalization.TranslateFormat("Desktop {0}", number)).ToArray();
		const float chipHeight = 32f, chipFont = 13.5f, chipGap = 8f;
		float[] widths = desktops.Select(name => MathF.Max(78f, MeasureText(name, chipFont, SKFontStyleWeight.Medium) + 28f)).ToArray();
		const float addWidth = 30f;
		float total = widths.Sum() + chipGap * 3f + addWidth;
		float x = 500f - total * 0.5f;
		for (int i = 0; i < desktops.Length; i++)
		{
			SKRect chip = SKRect.Create(x, 23f, widths[i], chipHeight);
			if (i == 0)
			{
				FillRect(canvas, chip, 13f, accent.WithAlpha((byte)(28 + pulse * 12f)));
				StrokeRect(canvas, chip, 13f, accent.WithAlpha((byte)(190 + pulse * 55f)), 1.5f);
			}
			else
			{
				FillRect(canvas, chip, 13f, light ? new SKColor(0, 0, 0, 12) : new SKColor(255, 255, 255, 18));
				StrokeRect(canvas, chip, 13f, ink.WithAlpha(light ? (byte)36 : (byte)44), 1f);
			}
			DrawCenteredText(canvas, desktops[i], chip.MidX, BaselineForTop(chip.Top, chip.Height, chipFont, SKFontStyleWeight.Medium),
				chipFont, SKFontStyleWeight.Medium, i == 0 ? accentText : ink.WithAlpha(light ? (byte)220 : (byte)215));
			x += widths[i] + chipGap;
		}
		SKRect addDesktop = SKRect.Create(x, 24f, addWidth, 30f);
		FillRect(canvas, addDesktop, 15f, light ? new SKColor(0, 0, 0, 12) : new SKColor(255, 255, 255, 18));
		StrokeRect(canvas, addDesktop, 15f, ink.WithAlpha(light ? (byte)36 : (byte)44), 1f);
		var plus = SetStroke(ink.WithAlpha(220), 1.6f);
		canvas.DrawLine(addDesktop.MidX - 4.5f, addDesktop.MidY, addDesktop.MidX + 4.5f, addDesktop.MidY, plus);
		canvas.DrawLine(addDesktop.MidX, addDesktop.MidY - 4.5f, addDesktop.MidX, addDesktop.MidY + 4.5f, plus);

		// Right-side close button.
		SKRect close = SKRect.Create(1000f - 26f - 30f, 24f, 30f, 30f);
		FillRect(canvas, close, 15f, light ? new SKColor(0, 0, 0, 12) : new SKColor(255, 255, 255, 18));
		StrokeRect(canvas, close, 15f, ink.WithAlpha(light ? (byte)36 : (byte)44), 1f);
		var closeInk = SetStroke(ink.WithAlpha(215), 1.6f);
		canvas.DrawLine(close.MidX - 4.2f, close.MidY - 4.2f, close.MidX + 4.2f, close.MidY + 4.2f, closeInk);
		canvas.DrawLine(close.MidX + 4.2f, close.MidY - 4.2f, close.MidX - 4.2f, close.MidY + 4.2f, closeInk);

		canvas.DrawLine(26f, 74f, 974f, 74f, SetStroke(ink.WithAlpha(light ? (byte)26 : (byte)34), 1f));

		// Window previews laid out by the real task view layout.
		var windows = TaskViewApps();
		var frames = new[]
		{
			new Rect(0, 0, 1280, 800), new Rect(0, 0, 820, 600), new Rect(0, 0, 1040, 760),
			new Rect(0, 0, 960, 640), new Rect(0, 0, 1280, 760)
		};
		Rect[] placement = TaskViewLayout.Arrange(new Size(FeatureDesignWidth, FeatureDesignHeight), frames);
		for (int i = 0; i < placement.Length && i < frames.Length; i++)
		{
			Rect placed = placement[i];
			var frame = SKRect.Create((float)placed.X, (float)placed.Y, (float)placed.Width, (float)placed.Height);
			bool selected = i == 0;
			if (frame.Width < 2f || frame.Height < 2f) continue;
			SKRect shadow = frame;
			shadow.Inflate(1.5f, 1.5f);
			shadow.Offset(0f, 6f);
			FillRect(canvas, shadow, 11f, new SKColor(0, 0, 0, light ? (byte)30 : (byte)85));

			FeatureDemoApp app = windows[i % windows.Count];
			canvas.Save();
			using (var clip = new SKRoundRect(frame, 10f))
				canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
			DrawWindowPreview(canvas, frame, i, app.Tint, light);
			canvas.Restore();
			StrokeRect(canvas, frame, 10f,
				selected ? accent.WithAlpha((byte)(195 + pulse * 55f)) : ink.WithAlpha(light ? (byte)74 : (byte)58), selected ? 2.3f : 1.2f);

			float captionTop = frame.Bottom + 7f;
			float captionFont = 13f;
			string title = FitText(app.Name, captionFont, SKFontStyleWeight.Medium, MathF.Max(42f, frame.Width - (selected ? 76f : 46f)));
			float titleWidth = MeasureText(title, captionFont, SKFontStyleWeight.Medium);
			float groupWidth = 18f + 7f + titleWidth;
			float startX = frame.MidX - groupWidth * 0.5f;
			DrawFeatureAppIcon(canvas, SKRect.Create(startX, captionTop + 3f, 18f, 18f), app);
			DrawText(canvas, title, startX + 25f, BaselineForTop(captionTop, 26f, captionFont, SKFontStyleWeight.Medium),
				captionFont, SKFontStyleWeight.Medium, ink.WithAlpha(light ? (byte)230 : (byte)220));
			if (selected)
			{
				SKRect closeTile = SKRect.Create(frame.Right - 24f, captionTop + 1f, 22f, 22f);
				FillRect(canvas, closeTile, 11f, light ? new SKColor(0, 0, 0, 18) : new SKColor(255, 255, 255, 28));
				var xInk = SetStroke(ink.WithAlpha(205), 1.5f);
				canvas.DrawLine(closeTile.MidX - 3.4f, closeTile.MidY - 3.4f, closeTile.MidX + 3.4f, closeTile.MidY + 3.4f, xInk);
				canvas.DrawLine(closeTile.MidX + 3.4f, closeTile.MidY - 3.4f, closeTile.MidX - 3.4f, closeTile.MidY + 3.4f, xInk);
			}
		}

		string hint = GlimbarLocalization.Translate("Drag a window to another desktop");
		DrawCenteredText(canvas, hint, 500f, 564f, 12.5f, SKFontStyleWeight.Normal,
			sub.WithAlpha(light ? (byte)185 : (byte)170));
	}

	private IReadOnlyList<FeatureDemoApp> FeatureApps()
	{
		if (_featureApps != null)
			return _featureApps;
		var apps = new List<FeatureDemoApp>();
		foreach (var app in _taskbarScene.Apps)
		{
			if (apps.Count >= 18 || string.IsNullOrWhiteSpace(app.Name) || !_taskbarScene.AppIcons.TryGetValue(app.AppKey, out SKImage? icon) || icon == null)
				continue;
			string name = app.Name.Trim();
			if (apps.Any(existing => string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
			apps.Add(new FeatureDemoApp(name, icon, FeatureTints[apps.Count % FeatureTints.Length]));
		}
		(string Key, FeatureGlyph Glyph)[] fallbackApps =
		[
			("Files", FeatureGlyph.Files), ("Music", FeatureGlyph.Music), ("Photos", FeatureGlyph.Photos),
			("Camera", FeatureGlyph.Camera), ("Terminal", FeatureGlyph.Terminal), ("Calculator", FeatureGlyph.Calculator),
			("Settings", FeatureGlyph.Settings), ("Weather", FeatureGlyph.Weather), ("Clock", FeatureGlyph.Clock),
			("Downloads", FeatureGlyph.Downloads), ("Videos", FeatureGlyph.Videos), ("Search", FeatureGlyph.Search),
			("Widgets", FeatureGlyph.Widgets), ("Web browser", FeatureGlyph.Browser), ("Messages", FeatureGlyph.Messages),
			("Calendar", FeatureGlyph.Calendar)
		];
		foreach (var (key, glyph) in fallbackApps)
		{
			string name = GlimbarLocalization.Translate(key);
			if (apps.Any(existing => string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
			if (key == "Files" && apps.Any(existing => NameHas(existing.Name, "explorer", "files", "finder", "文件"))) continue;
			if (key == "Music" && apps.Any(existing => NameHas(existing.Name, "spotify", "music", "cloudmusic", "netease", "foobar", "音乐"))) continue;
			if (key == "Web browser" && apps.Any(existing => NameHas(existing.Name, "browser", "chrome", "edge", "firefox", "cent", "opera", "brave", "vivaldi", "浏览器"))) continue;
			if (key == "Videos" && apps.Any(existing => NameHas(existing.Name, "video", "player", "vlc", "potplayer", "mpv", "视频", "播放器"))) continue;
			apps.Add(new FeatureDemoApp(name, null, FeatureTints[apps.Count % FeatureTints.Length], glyph));
		}
		_featureApps = apps;
		return apps;
	}

	private static bool NameHas(string name, params string[] keywords) =>
		keywords.Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase));

	private IReadOnlyList<FeatureDemoApp> TaskViewApps()
	{
		var windows = new List<FeatureDemoApp>();
		FeatureDemoApp Pick(string[] keywords, string fallbackKey, FeatureGlyph glyph, int tintIndex)
		{
			foreach (var app in _taskbarScene.Apps)
			{
				string name = app.Name?.Trim() ?? "";
				if (name.Length == 0 || windows.Any(existing => string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
					continue;
				if (!keywords.Any(keyword => name.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
					continue;
				_taskbarScene.AppIcons.TryGetValue(app.AppKey, out SKImage? icon);
				return new FeatureDemoApp(name, icon, FeatureTints[tintIndex], icon == null ? glyph : FeatureGlyph.None);
			}
			return new FeatureDemoApp(GlimbarLocalization.Translate(fallbackKey), null, FeatureTints[tintIndex], glyph);
		}
		windows.Add(Pick(["browser", "chrome", "edge", "firefox", "cent", "opera", "brave", "vivaldi"], "Web browser", FeatureGlyph.Browser, 0));
		windows.Add(Pick(["message", "chat", "mail", "qq", "wechat", "weixin", "telegram", "discord", "slack", "teams", "消息", "微信"], "Messages", FeatureGlyph.Messages, 5));
		windows.Add(Pick(["explorer", "files", "finder", "文件"], "Files", FeatureGlyph.Files, 3));
		windows.Add(Pick(["spotify", "music", "cloudmusic", "netease", "foobar", "音乐"], "Music", FeatureGlyph.Music, 4));
		windows.Add(Pick(["calendar", "setting", "notepad", "notes", "weather", "clock", "calendar", "日历", "设置", "记事本", "天气", "时钟"], "Calendar", FeatureGlyph.Calendar, 2));
		return windows;
	}

	private void DrawFeatureAppIcon(SKCanvas canvas, SKRect bounds, FeatureDemoApp app)
	{
		if (app.Icon != null)
		{
			canvas.DrawImage(app.Icon, bounds, new SKSamplingOptions(SKCubicResampler.Mitchell));
			return;
		}
		SKColor lightTint = BlendColor(app.Tint, SKColors.White, 0.22f);
		SKColor darkTint = BlendColor(app.Tint, SKColors.Black, 0.16f);
		using var shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top),
			new SKPoint(bounds.Right, bounds.Bottom), new[] { lightTint, darkTint }, SKShaderTileMode.Clamp);
		using var paint = new SKPaint { IsAntialias = true, Shader = shader };
		float radius = bounds.Width * 0.23f;
		canvas.DrawRoundRect(bounds, radius, radius, paint);
		if (app.Glyph != FeatureGlyph.None)
		{
			DrawFeatureGlyph(canvas, bounds, app.Glyph, app.Tint);
			return;
		}
		string initial = FirstTextElement(app.Name);
		if (initial.Length == 0) return;
		float fontSize = bounds.Width * 0.42f;
		float width = MeasureText(initial, fontSize, SKFontStyleWeight.SemiBold);
		float baseline = bounds.MidY - (GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), fontSize).Metrics.Ascent
			+ GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), fontSize).Metrics.Descent) * 0.5f;
		DrawText(canvas, initial, bounds.MidX - width * 0.5f, baseline, fontSize, SKFontStyleWeight.SemiBold, SKColors.White.WithAlpha(242));
	}

	private void DrawFolderIcon(SKCanvas canvas, SKRect bounds, IReadOnlyList<FeatureDemoApp> apps)
	{
		bool light = _theme.LightSurface;
		SKColor start = light ? new SKColor(0, 0, 0, 26) : new SKColor(255, 255, 255, 42);
		SKColor end = light ? new SKColor(0, 0, 0, 9) : new SKColor(255, 255, 255, 17);
		using var shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top),
			new SKPoint(bounds.Right, bounds.Bottom), new[] { start, end }, SKShaderTileMode.Clamp);
		using var paint = new SKPaint { IsAntialias = true, Shader = shader };
		float radius = bounds.Width * 0.245f;
		canvas.DrawRoundRect(bounds, radius, radius, paint);
		StrokeRect(canvas, bounds, radius, _primaryTextColor.WithAlpha(light ? (byte)48 : (byte)54), 1.1f);
		const int count = 4;
		float mini = bounds.Width * 0.355f;
		float gap = bounds.Width * 0.028f;
		float total = mini * 2f + gap;
		float left = bounds.MidX - total * 0.5f, top = bounds.MidY - total * 0.5f;
		for (int i = 0; i < count; i++)
		{
			FeatureDemoApp app = apps[(3 + i) % apps.Count];
			DrawFeatureAppIcon(canvas, SKRect.Create(left + (i % 2) * (mini + gap), top + (i / 2) * (mini + gap), mini, mini), app);
		}
	}

	private void DrawWindowPreview(SKCanvas canvas, SKRect frame, int style, SKColor tint, bool light)
	{
		float w = frame.Width, h = frame.Height;
		float x = frame.Left, y = frame.Top;
		SKColor background = light ? new SKColor(252, 252, 254) : new SKColor(28, 31, 42);
		SKColor panel = light ? new SKColor(0, 0, 0, 11) : new SKColor(255, 255, 255, 15);
		SKColor line = light ? new SKColor(0, 0, 0, 34) : new SKColor(255, 255, 255, 38);
		SKColor dim = light ? new SKColor(0, 0, 0, 18) : new SKColor(255, 255, 255, 20);
		canvas.DrawRect(frame, SetFill(background));
		void Bar(float bx, float by, float bw, float bh, SKColor color, float radius = 2.5f)
		{
			if (bw > 0.5f && bh > 0.5f)
				FillRect(canvas, SKRect.Create(bx, by, MathF.Max(0.5f, bw), MathF.Max(0.5f, bh)), MathF.Min(radius, bh * 0.5f), color);
		}

		switch (style % 5)
		{
			case 0:
			{
				float barH = MathF.Max(12f, h * 0.16f);
				canvas.DrawRect(SKRect.Create(x, y, w, barH), SetFill(panel));
				for (int dot = 0; dot < 3; dot++)
					canvas.DrawCircle(x + w * 0.065f + dot * w * 0.048f, y + barH * 0.5f, MathF.Max(1.2f, w * 0.011f),
						SetFill(new SKColor(255, 132, 118, 190)));
				Bar(x + w * 0.23f, y + barH * 0.29f, w * 0.48f, barH * 0.42f, dim, barH * 0.21f);
				float contentTop = y + barH + h * 0.075f;
				SKRect hero = SKRect.Create(x + w * 0.075f, contentTop, w * 0.55f, h * 0.47f);
				using (var shader = SKShader.CreateLinearGradient(new SKPoint(hero.Left, hero.Top), new SKPoint(hero.Right, hero.Bottom),
					new[] { tint.WithAlpha(light ? (byte)120 : (byte)155), tint.WithAlpha(28) }, SKShaderTileMode.Clamp))
				using (var paint = new SKPaint { IsAntialias = true, Shader = shader })
					canvas.DrawRoundRect(hero, 6f, 6f, paint);
				Bar(hero.Left + hero.Width * 0.09f, hero.Bottom - hero.Height * 0.35f, hero.Width * 0.52f, MathF.Max(3f, h * 0.04f), SKColors.White.WithAlpha(215));
				Bar(hero.Left + hero.Width * 0.09f, hero.Bottom - hero.Height * 0.19f, hero.Width * 0.33f, MathF.Max(2f, h * 0.027f), SKColors.White.WithAlpha(150));
				float sideX = hero.Right + w * 0.045f;
				float sideW = x + w * 0.925f - sideX;
				for (int card = 0; card < 2; card++)
				{
					float cardY = contentTop + card * (h * 0.25f);
					Bar(sideX, cardY, sideW, h * 0.19f, panel, 5f);
					Bar(sideX + sideW * 0.1f, cardY + h * 0.055f, sideW * 0.52f, 3f, line);
					Bar(sideX + sideW * 0.1f, cardY + h * 0.10f, sideW * 0.34f, 2.5f, dim);
				}
				break;
			}
			case 1:
			{
				float sideW = w * 0.28f;
				canvas.DrawRect(SKRect.Create(x, y, sideW, h), SetFill(panel));
				float rowH = MathF.Max(16f, h * 0.225f);
				for (int i = 0; i < 3; i++)
				{
					float cy = y + rowH * (i + 0.5f) + h * 0.08f;
					canvas.DrawCircle(x + sideW * 0.28f, cy, MathF.Min(sideW * 0.14f, rowH * 0.28f), SetFill(tint.WithAlpha((byte)(i == 0 ? 200 : 95))));
					Bar(x + sideW * 0.5f, cy - 3f, sideW * 0.34f, 3f, line);
					Bar(x + sideW * 0.5f, cy + 3f, sideW * 0.25f, 2.2f, dim);
				}
				float listX = x + sideW + w * 0.06f;
				float listW = x + w * 0.94f - listX;
				Bar(listX, y + h * 0.09f, listW * 0.36f, MathF.Max(4f, h * 0.045f), line, 3f);
				for (int i = 0; i < 3; i++)
				{
					bool outgoing = i % 2 == 0;
					float bw = listW * (outgoing ? 0.72f : 0.84f);
					float bx = outgoing ? listX : listX + listW - bw;
					float by = y + h * (0.25f + i * 0.215f);
					Bar(bx, by, bw, h * 0.15f, outgoing ? panel : tint.WithAlpha(light ? (byte)95 : (byte)125), h * 0.065f);
					Bar(bx + bw * 0.12f, by + h * 0.052f, bw * 0.68f, 3f, outgoing ? line : SKColors.White.WithAlpha(210));
					Bar(bx + bw * 0.12f, by + h * 0.09f, bw * 0.43f, 2.4f, outgoing ? dim : SKColors.White.WithAlpha(140));
				}
				break;
			}
			case 2:
			{
				float topH = MathF.Max(13f, h * 0.15f);
				canvas.DrawRect(SKRect.Create(x, y, w, topH), SetFill(panel));
				Bar(x + w * 0.065f, y + topH * 0.34f, w * 0.2f, topH * 0.3f, line);
				Bar(x + w * 0.32f, y + topH * 0.34f, w * 0.16f, topH * 0.3f, dim);
				float sideW = w * 0.23f;
				canvas.DrawRect(SKRect.Create(x, y + topH, sideW, h - topH), SetFill(panel));
				for (int i = 0; i < 3; i++)
					Bar(x + sideW * 0.18f, y + topH + h * (0.11f + i * 0.15f), sideW * 0.62f, MathF.Max(3f, h * 0.04f), i == 0 ? tint.WithAlpha(180) : dim);
				float gridX = x + sideW + w * 0.055f;
				float gridW = x + w * 0.945f - gridX;
				float tileW = gridW * 0.29f, tileH = MathF.Max(19f, h * 0.235f);
				for (int i = 0; i < 6; i++)
				{
					float tx = gridX + (i % 3) * (tileW + gridW * 0.06f);
					float ty = y + topH + h * 0.075f + (i / 3) * (tileH + h * 0.085f);
					Bar(tx, ty, tileW, tileH, panel, 5f);
					SKColor folder = i == 0 ? tint : new SKColor(243, 184, 94);
					Bar(tx + tileW * 0.26f, ty + tileH * 0.22f, tileW * 0.48f, tileH * 0.34f, folder.WithAlpha((byte)(i == 0 ? 190 : 120)), 3f);
					Bar(tx + tileW * 0.18f, ty + tileH * 0.66f, tileW * 0.64f, 2.8f, dim);
				}
				break;
			}
			case 3:
			{
				float size = MathF.Min(h * 0.6f, w * 0.4f);
				SKRect art = SKRect.Create(x + w * 0.075f, y + (h - size) * 0.5f, size, size);
				using (var shader = SKShader.CreateLinearGradient(new SKPoint(art.Left, art.Top), new SKPoint(art.Right, art.Bottom),
					new[] { BlendColor(tint, SKColors.White, 0.3f), BlendColor(tint, SKColors.Black, 0.32f) }, SKShaderTileMode.Clamp))
				using (var paint = new SKPaint { IsAntialias = true, Shader = shader })
					canvas.DrawRoundRect(art, 8f, 8f, paint);
				canvas.DrawCircle(art.MidX, art.MidY, size * 0.22f, SetStroke(SKColors.White.WithAlpha(165), MathF.Max(1.4f, size * 0.035f)));
				canvas.DrawCircle(art.MidX, art.MidY, size * 0.045f, SetFill(SKColors.White.WithAlpha(190)));
				float infoX = art.Right + w * 0.06f;
				float infoW = x + w * 0.93f - infoX;
				Bar(infoX, y + h * 0.22f, infoW * 0.67f, MathF.Max(4f, h * 0.047f), line, 3f);
				Bar(infoX, y + h * 0.31f, infoW * 0.46f, MathF.Max(3f, h * 0.031f), dim, 2f);
				float waveTop = y + h * 0.47f, waveHeight = h * 0.21f;
				int bars = 19;
				for (int i = 0; i < bars; i++)
				{
					float t = i / (float)(bars - 1);
					float level = 0.25f + 0.75f * MathF.Abs(MathF.Sin((float)(i * 0.72 + 0.6)) * MathF.Cos((float)(i * 0.27)));
					float barW = MathF.Max(1.8f, infoW / (bars * 1.8f));
					float barX = infoX + t * (infoW - barW);
					float bh = MathF.Max(3f, waveHeight * level);
					Bar(barX, waveTop + (waveHeight - bh) * 0.5f, barW, bh, tint.WithAlpha((byte)(130 + level * 95)), barW * 0.5f);
				}
				Bar(infoX, y + h * 0.81f, infoW, 3.2f, dim, 1.6f);
				Bar(infoX, y + h * 0.81f, infoW * 0.42f, 3.2f, tint.WithAlpha(220), 1.6f);
				break;
			}
			default:
			{
				float pad = w * 0.075f;
				Bar(x + pad, y + h * 0.11f, w * 0.3f, MathF.Max(4f, h * 0.047f), line, 3f);
				float leftW = w * 0.5f;
				for (int i = 0; i < 4; i++)
					Bar(x + pad, y + h * (0.26f + i * 0.125f), leftW * (i == 1 ? 0.68f : 0.92f), MathF.Max(2.6f, h * 0.032f), i == 0 ? tint.WithAlpha(160) : dim, 2f);
				SKRect card = SKRect.Create(x + w * 0.57f, y + h * 0.16f, w * 0.36f, h * 0.68f);
				Bar(card.Left, card.Top, card.Width, card.Height, panel, 7f);
				int columns = 4, rows = 4;
				float cellW = (card.Width - card.Width * 0.24f) / columns;
				float cellH = (card.Height - card.Height * 0.28f) / rows;
				for (int i = 0; i < columns * rows; i++)
				{
					float cx = card.Left + card.Width * 0.12f + (i % columns) * cellW;
					float cy = card.Top + card.Height * 0.18f + (i / columns) * cellH;
					Bar(cx, cy, cellW * 0.58f, cellH * 0.48f, i == 5 ? tint.WithAlpha(215) : dim, 2.4f);
				}
				break;
			}
		}
	}

	private SKPaint SetFill(SKColor color)
	{
		_fillPaint.Style = SKPaintStyle.Fill;
		_fillPaint.Color = color;
		return _fillPaint;
	}

	private void DrawFeatureGlyph(SKCanvas canvas, SKRect bounds, FeatureGlyph glyph, SKColor tint)
	{
		float s = MathF.Min(bounds.Width, bounds.Height);
		float cx = bounds.MidX, cy = bounds.MidY;
		SKColor ink = SKColors.White.WithAlpha(242);
		float strokeWidth = MathF.Max(1.3f, s * 0.085f);
		SKPaint stroke = SetStroke(ink, strokeWidth);
		stroke.StrokeCap = SKStrokeCap.Round;
		stroke.StrokeJoin = SKStrokeJoin.Round;
		switch (glyph)
		{
			case FeatureGlyph.Files:
				FillRect(canvas, SKRect.Create(cx - s * 0.27f, cy - s * 0.25f, s * 0.25f, s * 0.2f), s * 0.06f, ink);
				FillRect(canvas, SKRect.Create(cx - s * 0.27f, cy - s * 0.12f, s * 0.54f, s * 0.38f), s * 0.08f, ink);
				break;
			case FeatureGlyph.Music:
				canvas.DrawCircle(cx - s * 0.16f, cy + s * 0.2f, s * 0.1f, SetFill(ink));
				canvas.DrawCircle(cx + s * 0.16f, cy + s * 0.11f, s * 0.1f, SetFill(ink));
				canvas.DrawLine(cx - s * 0.07f, cy + s * 0.2f, cx - s * 0.07f, cy - s * 0.2f, stroke);
				canvas.DrawLine(cx + s * 0.25f, cy + s * 0.11f, cx + s * 0.25f, cy - s * 0.29f, stroke);
				stroke.StrokeWidth = MathF.Max(2.2f, s * 0.11f);
				canvas.DrawLine(cx - s * 0.07f, cy - s * 0.21f, cx + s * 0.25f, cy - s * 0.3f, stroke);
				break;
			case FeatureGlyph.Photos:
				using (var builder = new SKPathBuilder())
				{
					builder.MoveTo(cx - s * 0.32f, cy + s * 0.27f);
					builder.LineTo(cx - s * 0.06f, cy - s * 0.18f);
					builder.LineTo(cx + s * 0.08f, cy + s * 0.02f);
					builder.LineTo(cx + s * 0.2f, cy - s * 0.09f);
					builder.LineTo(cx + s * 0.34f, cy + s * 0.27f);
					builder.Close();
					using SKPath path = builder.Detach();
					canvas.DrawPath(path, SetFill(ink));
				}
				canvas.DrawCircle(cx + s * 0.22f, cy - s * 0.22f, s * 0.075f, SetFill(ink));
				break;
			case FeatureGlyph.Camera:
				FillRect(canvas, SKRect.Create(cx - s * 0.12f, cy - s * 0.28f, s * 0.24f, s * 0.14f), s * 0.04f, ink);
				FillRect(canvas, SKRect.Create(cx - s * 0.3f, cy - s * 0.18f, s * 0.6f, s * 0.4f), s * 0.09f, ink);
				canvas.DrawCircle(cx, cy + s * 0.02f, s * 0.115f, SetFill(BlendColor(tint, SKColors.Black, 0.18f)));
				canvas.DrawCircle(cx, cy + s * 0.02f, s * 0.045f, SetFill(ink));
				break;
			case FeatureGlyph.Terminal:
			{
				const string prompt = ">_";
				float fontSize = s * 0.44f;
				float width = MeasureText(prompt, fontSize, SKFontStyleWeight.SemiBold);
				float baseline = cy - (GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), fontSize).Metrics.Ascent
					+ GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), fontSize).Metrics.Descent) * 0.5f;
				DrawText(canvas, prompt, cx - width * 0.5f, baseline, fontSize, SKFontStyleWeight.SemiBold, ink);
				break;
			}
			case FeatureGlyph.Calculator:
				StrokeRect(canvas, SKRect.Create(cx - s * 0.23f, cy - s * 0.3f, s * 0.46f, s * 0.6f), s * 0.08f, ink, strokeWidth);
				FillRect(canvas, SKRect.Create(cx - s * 0.13f, cy - s * 0.21f, s * 0.26f, s * 0.08f), s * 0.025f, ink);
				for (int i = 0; i < 6; i++)
					FillRect(canvas, SKRect.Create(cx + (i % 2 == 0 ? -s * 0.14f : s * 0.03f), cy - s * 0.05f + (i / 2) * s * 0.1f,
						s * 0.11f, s * 0.05f), s * 0.02f, ink);
				break;
			case FeatureGlyph.Settings:
				canvas.DrawCircle(cx, cy, s * 0.2f, SetStroke(ink, MathF.Max(1.6f, s * 0.1f)));
				for (int i = 0; i < 8; i++)
				{
					float angle = i * MathF.PI / 4f;
					canvas.DrawLine(cx + MathF.Cos(angle) * s * 0.28f, cy + MathF.Sin(angle) * s * 0.28f,
						cx + MathF.Cos(angle) * s * 0.36f, cy + MathF.Sin(angle) * s * 0.36f, SetStroke(ink, MathF.Max(1.4f, s * 0.085f)));
				}
				canvas.DrawCircle(cx, cy, s * 0.055f, SetFill(ink));
				break;
			case FeatureGlyph.Weather:
				canvas.DrawCircle(cx, cy, s * 0.16f, SetFill(ink));
				for (int i = 0; i < 8; i++)
				{
					float angle = i * MathF.PI / 4f;
					canvas.DrawLine(cx + MathF.Cos(angle) * s * 0.24f, cy + MathF.Sin(angle) * s * 0.24f,
						cx + MathF.Cos(angle) * s * 0.34f, cy + MathF.Sin(angle) * s * 0.34f, stroke);
				}
				break;
			case FeatureGlyph.Clock:
				canvas.DrawCircle(cx, cy, s * 0.27f, SetStroke(ink, MathF.Max(1.6f, s * 0.095f)));
				canvas.DrawLine(cx, cy, cx, cy - s * 0.17f, stroke);
				canvas.DrawLine(cx, cy, cx + s * 0.12f, cy + s * 0.05f, stroke);
				break;
			case FeatureGlyph.Downloads:
				canvas.DrawLine(cx, cy - s * 0.25f, cx, cy + s * 0.1f, stroke);
				canvas.DrawLine(cx - s * 0.14f, cy - s * 0.02f, cx, cy + s * 0.12f, stroke);
				canvas.DrawLine(cx + s * 0.14f, cy - s * 0.02f, cx, cy + s * 0.12f, stroke);
				canvas.DrawLine(cx - s * 0.24f, cy + s * 0.27f, cx + s * 0.24f, cy + s * 0.27f, stroke);
				break;
			case FeatureGlyph.Videos:
				StrokeRect(canvas, SKRect.Create(cx - s * 0.3f, cy - s * 0.22f, s * 0.6f, s * 0.44f), s * 0.1f, ink, strokeWidth);
				using (var builder = new SKPathBuilder())
				{
					builder.MoveTo(cx - s * 0.07f, cy - s * 0.11f);
					builder.LineTo(cx + s * 0.12f, cy);
					builder.LineTo(cx - s * 0.07f, cy + s * 0.11f);
					builder.Close();
					using SKPath play = builder.Detach();
					canvas.DrawPath(play, SetFill(ink));
				}
				break;
			case FeatureGlyph.Search:
				canvas.DrawCircle(cx - s * 0.05f, cy - s * 0.05f, s * 0.17f, SetStroke(ink, MathF.Max(1.8f, s * 0.1f)));
				canvas.DrawLine(cx + s * 0.08f, cy + s * 0.08f, cx + s * 0.19f, cy + s * 0.19f, SetStroke(ink, MathF.Max(1.8f, s * 0.11f)));
				break;
			case FeatureGlyph.Widgets:
				for (int i = 0; i < 4; i++)
					FillRect(canvas, SKRect.Create(cx + (i % 2 == 0 ? -s * 0.24f : s * 0.03f), cy + (i / 2 == 0 ? -s * 0.24f : s * 0.03f), s * 0.21f, s * 0.21f), s * 0.06f, ink);
				break;
			case FeatureGlyph.Browser:
				canvas.DrawCircle(cx, cy, s * 0.27f, SetStroke(ink, MathF.Max(1.6f, s * 0.09f)));
				canvas.DrawOval(SKRect.Create(cx - s * 0.13f, cy - s * 0.27f, s * 0.26f, s * 0.54f), SetStroke(ink, MathF.Max(1.4f, s * 0.08f)));
				canvas.DrawLine(cx - s * 0.27f, cy, cx + s * 0.27f, cy, SetStroke(ink, MathF.Max(1.4f, s * 0.08f)));
				break;
			case FeatureGlyph.Messages:
				FillRect(canvas, SKRect.Create(cx - s * 0.28f, cy - s * 0.25f, s * 0.56f, s * 0.38f), s * 0.14f, ink);
				using (var builder = new SKPathBuilder())
				{
					builder.MoveTo(cx - s * 0.14f, cy + s * 0.1f);
					builder.LineTo(cx - s * 0.16f, cy + s * 0.27f);
					builder.LineTo(cx + s * 0.02f, cy + s * 0.11f);
					builder.Close();
					using SKPath tail = builder.Detach();
					canvas.DrawPath(tail, SetFill(ink));
				}
				SKColor cutout = BlendColor(tint, SKColors.Black, 0.22f);
				for (int i = -1; i <= 1; i++)
					canvas.DrawCircle(cx + i * s * 0.12f, cy - s * 0.06f, s * 0.04f, SetFill(cutout));
				break;
			case FeatureGlyph.Calendar:
				StrokeRect(canvas, SKRect.Create(cx - s * 0.25f, cy - s * 0.22f, s * 0.5f, s * 0.47f), s * 0.08f, ink, strokeWidth);
				canvas.DrawLine(cx - s * 0.25f, cy - s * 0.07f, cx + s * 0.25f, cy - s * 0.07f, stroke);
				canvas.DrawLine(cx - s * 0.12f, cy - s * 0.3f, cx - s * 0.12f, cy - s * 0.16f, stroke);
				canvas.DrawLine(cx + s * 0.12f, cy - s * 0.3f, cx + s * 0.12f, cy - s * 0.16f, stroke);
				for (int i = 0; i < 3; i++)
					canvas.DrawCircle(cx + (i - 1) * s * 0.12f, cy + s * 0.09f, s * 0.035f, SetFill(ink));
				break;
		}
	}

	private SKPaint SetStroke(SKColor color, float width)
	{
		_strokePaint.Style = SKPaintStyle.Stroke;
		_strokePaint.StrokeWidth = width;
		_strokePaint.Color = color;
		return _strokePaint;
	}

	private void FillRect(SKCanvas canvas, SKRect rect, float radius, SKColor color)
	{
		if (rect.Width <= 0f || rect.Height <= 0f) return;
		_fillPaint.Style = SKPaintStyle.Fill;
		_fillPaint.Color = color;
		if (radius <= 0f) canvas.DrawRect(rect, _fillPaint);
		else canvas.DrawRoundRect(rect, radius, radius, _fillPaint);
	}

	private void StrokeRect(SKCanvas canvas, SKRect rect, float radius, SKColor color, float width)
	{
		if (rect.Width <= 0f || rect.Height <= 0f) return;
		_strokePaint.Style = SKPaintStyle.Stroke;
		_strokePaint.StrokeWidth = width;
		_strokePaint.Color = color;
		if (radius <= 0f) canvas.DrawRect(rect, _strokePaint);
		else canvas.DrawRoundRect(rect, radius, radius, _strokePaint);
	}

	private void DrawCenteredText(SKCanvas canvas, string text, float centerX, float baseline, float size, SKFontStyleWeight weight, SKColor color)
	{
		float width = MeasureText(text, size, weight);
		DrawText(canvas, text, centerX - width * 0.5f, baseline, size, weight, color);
	}

	private string FitText(string text, float size, SKFontStyleWeight weight, float maxWidth)
	{
		if (MeasureText(text, size, weight) <= maxWidth) return text;
		const string ellipsis = "…";
		if (MeasureText(ellipsis, size, weight) > maxWidth) return "";
		var builder = new StringBuilder();
		TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text);
		while (enumerator.MoveNext())
		{
			string element = (string)enumerator.Current;
			if (MeasureText(builder + element + ellipsis, size, weight) > maxWidth) break;
			builder.Append(element);
		}
		return builder.Length > 0 ? builder + ellipsis : ellipsis;
	}

	private static string FirstTextElement(string text)
	{
		string trimmed = text.Trim();
		return trimmed.Length == 0 ? "" : StringInfo.GetNextTextElement(trimmed);
	}

	private static SKColor BlendColor(SKColor from, SKColor to, float amount)
	{
		float t = Math.Clamp(amount, 0f, 1f);
		return new SKColor(
			(byte)MathF.Round(from.Red + (to.Red - from.Red) * t),
			(byte)MathF.Round(from.Green + (to.Green - from.Green) * t),
			(byte)MathF.Round(from.Blue + (to.Blue - from.Blue) * t),
			(byte)MathF.Round(from.Alpha + (to.Alpha - from.Alpha) * t));
	}
}
