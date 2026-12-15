using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

public sealed record ThemePalette
{
	public const string DefaultSurfaceKey = "black";
	public const string DefaultAccentKey = "lilac";
	// The key of a colour the user picked themselves. The value lives in AppSettings.AccentCustom.
	public const string CustomAccentKey = "custom";
	public const string DefaultCustomAccent = "#C3A6FF";

	private static readonly SKColor Graphite = new(28, 28, 30);

	public static readonly IReadOnlyList<(string Key, string Label)> SurfacesWithMatchingAccents =
	[
		("rose", "Rosé"),
		("lavender", "Lavender"),
		("peach", "Peach"),
		("sakura", "Sakura"),
		("candyglass", "Candy glass"),
		("christmas", "Christmas")
	];

	public static readonly IReadOnlyList<(string Key, string Label)> SurfaceOptions;

	public static readonly IReadOnlyList<(string Key, string Label)> AccentOptions =
	[
		("white", "White"),
		("system", "Windows accent"),
		("blue", "Blue"),
		("purple", "Purple"),
		("pink", "Pink"),
		("orange", "Orange"),
		("green", "Green"),
		("teal", "Teal"),
		("blush", "Blush"),
		(DefaultAccentKey, "Lilac"),
		("peach", "Peach"),
		("sakura", "Sakura pink"),
		("holly", "Holly red"),
		(CustomAccentKey, "Custom colour")
	];

	static ThemePalette()
	{
		List<(string Key, string Label)> surfaces =
		[
			(DefaultSurfaceKey, "Black"),
			("pureblack", "Pure black"),
			("purewhite", "Pure white"),
			("graphite", "Graphite"),
			("glass", "Glass")
		];
		if (AcrylicWindowTarget.IsSupported())
		{
			surfaces.Add(("acrylic", "Acrylic"));
		}
		surfaces.Add(("chroma", "Chroma"));
		surfaces.Add(("chromablack", "Chroma black"));
		surfaces.AddRange(SurfacesWithMatchingAccents);
		SurfaceOptions = surfaces.AsReadOnly();
	}

	public ThemePalette(string name, SKColor pill, bool glass, SKColor accent, SKColor? edge = null)
	{
		Name = name;
		Pill = pill;
		Glass = glass;
		Accent = accent;
		Edge = edge;
		Palette = AccentPalette.FromColors(ToRgb(accent), ToRgb(pill));
	}

	public string Name { get; set; }
	public SKColor Pill { get; set; }
	public bool Glass { get; set; }
	public SKColor Accent { get; set; }
	public SKColor? Edge { get; set; }
	public AccentPalette Palette { get; }
	public ChromaFinish? Chroma => ChromaFinish.FromThemeName(Name);
	public SKColor OnAccent => ToSkColor(Palette.Text);
	public bool Acrylic => Name == "acrylic";
	public bool LightSurface => Pill.Alpha == 255 && (Pill.Red * 299 + Pill.Green * 587 + Pill.Blue * 114) / 1000 > 160;

	public static RgbColor ToRgb(SKColor color) => new(color.Red, color.Green, color.Blue);

	public static SKColor ToSkColor(RgbColor color) => new(color.R, color.G, color.B);

	public static string? GetMatchingAccentKey(string? surfaceKey) => surfaceKey switch
	{
		"rose" or "candyglass" => "blush",
		"lavender" => "lilac",
		"peach" => "peach",
		"sakura" => "sakura",
		"christmas" => "holly",
		_ => null
	};

	// Acrylic uses the Windows backdrop and does not share the adjustable glass blur.
	public static bool UsesGlassBlur(string? surfaceKey) => surfaceKey is "glass" or "candyglass" or "christmas";

	public static ThemePalette Resolve(string surfaceKey, string? accentKey)
		=> Resolve(surfaceKey, accentKey, null);

	public static ThemePalette Resolve(string surfaceKey, string? accentKey, string? customAccent)
	{
		if (surfaceKey == "acrylic" && !AcrylicWindowTarget.IsSupported())
		{
			surfaceKey = DefaultSurfaceKey;
		}

		(SKColor Pill, bool Glass, SKColor? Edge) surface = surfaceKey switch
		{
			"pureblack" => (SKColors.Black, false, null),
			"purewhite" => (SKColors.White, false, new SKColor(0, 0, 0, 38)),
			"graphite" => (Graphite, false, null),
			"glass" or "christmas" => (new SKColor(20, 20, 22, 210), true, null),
			"acrylic" => (new SKColor(18, 18, 20, 158), true, null),
			"chroma" => (new SKColor(210, 214, 220), false, null),
			"chromablack" => (new SKColor(26, 28, 32), false, null),
			"rose" => (new SKColor(58, 23, 43), false, new SKColor(232, 180, 160)),
			"lavender" => (new SKColor(39, 29, 64), false, new SKColor(195, 166, 255)),
			"peach" => (new SKColor(58, 34, 28), false, new SKColor(255, 200, 168)),
			"sakura" => (new SKColor(44, 21, 34), false, new SKColor(255, 196, 210)),
			"candyglass" => (new SKColor(58, 22, 44, 200), true, new SKColor(255, 183, 213)),
			_ => (new SKColor(11, 11, 12), false, null)
		};

		SKColor accent = ResolveAccent(accentKey, customAccent);
		if ((surfaceKey is "purewhite" or "chroma") && accent.Red > 224 && accent.Green > 224 && accent.Blue > 224)
		{
			accent = Graphite;
		}
		return new ThemePalette(surfaceKey, surface.Pill, surface.Glass, accent, surface.Edge);
	}

	public static SKColor ResolveAccent(string? accentKey, string? customAccent = null) => accentKey switch
	{
		"system" => ReadWindowsAccent(),
		"blue" => new SKColor(10, 132, 255),
		"purple" => new SKColor(191, 90, 242),
		"pink" => new SKColor(255, 55, 95),
		"orange" => new SKColor(255, 159, 10),
		"green" => new SKColor(48, 209, 88),
		"teal" => new SKColor(100, 210, 255),
		"blush" => new SKColor(255, 143, 177),
		"lilac" => new SKColor(195, 166, 255),
		"peach" => new SKColor(255, 179, 138),
		"sakura" => new SKColor(255, 183, 197),
		"holly" => new SKColor(229, 72, 77),
		CustomAccentKey => ParseCustomAccent(customAccent),
		_ => SKColors.White
	};

	// Only a plain #RRGGBB value is accepted, so a hand-edited settings file cannot smuggle in a format string.
	public static string NormalizeCustomAccent(string? value)
	{
		string text = value?.Trim() ?? "";
		if (text.Length != 7 || text[0] != '#' || text.AsSpan(1).ContainsAnyExcept("0123456789ABCDEFabcdef"))
		{
			return DefaultCustomAccent;
		}
		return text.ToUpperInvariant();
	}

	private static SKColor ParseCustomAccent(string? value)
	{
		string hex = NormalizeCustomAccent(value);
		// NormalizeCustomAccent guarantees "#" followed by exactly six hexadecimal digits.
		return new SKColor(
			byte.Parse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
			byte.Parse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
			byte.Parse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
	}

	private static SKColor ReadWindowsAccent()
	{
		try
		{
			using var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
			if (dwm?.GetValue("AccentColor") is int abgr)
			{
				return new SKColor((byte)(abgr & 0xff), (byte)((abgr >> 8) & 0xff), (byte)((abgr >> 16) & 0xff));
			}
		}
		catch (System.Exception error) when (error is System.Security.SecurityException or System.UnauthorizedAccessException or System.IO.IOException)
		{
			return SKColors.White;
		}
		return SKColors.White;
	}

	public void Deconstruct(out string name, out SKColor pill, out bool glass, out SKColor accent, out SKColor? edge)
	{
		name = Name;
		pill = Pill;
		glass = Glass;
		accent = Accent;
		edge = Edge;
	}
}
