using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class IconPainter
{
	public const float DefaultStrokeWidth = 1.75f;

	internal static float MinimumStrokeWidthPixels { get; set; } = 1.5f;

	private static readonly Dictionary<LucideIcon, SKPath> _iconPathCache = new Dictionary<LucideIcon, SKPath>();

	private static readonly object _cacheLock = new object();

	[ThreadStatic]
	private static SKPaint? _threadPaint;

	[ThreadStatic]
	private static Dictionary<(LucideIcon Icon, float Scale, float Stroke), SKPath>? _outlines;

	private static SKPaint ThreadPaint => _threadPaint ??= new SKPaint
	{
		IsAntialias = true,
		StrokeCap = SKStrokeCap.Round,
		StrokeJoin = SKStrokeJoin.Round
	};

	[ThreadStatic]
	private static float _pixelSnap;

	internal static float PixelSnap { get => _pixelSnap; set => _pixelSnap = value; }

	public static float SnapCenterX(SKCanvas canvas, float centerX, float size)
	{
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX != 0f || totalMatrix.SkewY != 0f || totalMatrix.ScaleX <= 0f || totalMatrix.ScaleY <= 0f)
		{
			return centerX;
		}
		float left = centerX - size / 2f;
		float deviceLeft = totalMatrix.MapPoint(new SKPoint(left, 0f)).X;
		return left + (1f - _pixelSnap) * (FrameRounding.RoundToPixel(deviceLeft) - deviceLeft) / totalMatrix.ScaleX + size / 2f;
	}

	public static void DrawIconInBounds(SKCanvas canvas, LucideIcon icon, SKRect bounds, SKColor color, bool filled = false, float strokeWidth = 1.75f)
	{
		SKPath path = GetIconPath(icon);
		float size = MathF.Min(bounds.Width, bounds.Height);
		float iconScale = size / 24f;
		SKPaint paint = ThreadPaint;
		paint.Color = color;
		paint.Style = filled ? SKPaintStyle.StrokeAndFill : SKPaintStyle.Stroke;
		SKPoint origin = new SKPoint(bounds.MidX - size / 2f, bounds.MidY - size / 2f);
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX == 0f && totalMatrix.SkewY == 0f && totalMatrix.ScaleX > 0f && totalMatrix.ScaleY > 0f)
		{
			SKPoint deviceOrigin = totalMatrix.MapPoint(origin);
			float snapWeight = 1f - _pixelSnap;
			origin.X += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.X) - deviceOrigin.X) / totalMatrix.ScaleX;
			origin.Y += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.Y) - deviceOrigin.Y) / totalMatrix.ScaleY;
			strokeWidth = MathF.Max(strokeWidth, MinimumStrokeWidthPixels / (iconScale * totalMatrix.ScaleX));
		}
		paint.StrokeWidth = strokeWidth;
		canvas.Save();
		canvas.Translate(origin.X, origin.Y);
		canvas.Scale(iconScale);
		// Raster Skia expands a stroke at the current resolution on every draw. Keep the
		// resulting paths for repeated sizes. Ganesh and hairlines rasterize differently.
		float scale = totalMatrix.ScaleX * iconScale;
		if (!filled && scale > 0 && scale * strokeWidth > 1f && totalMatrix.SkewX == 0 && totalMatrix.SkewY == 0 &&
			totalMatrix.ScaleX == totalMatrix.ScaleY && totalMatrix.Persp0 == 0 && totalMatrix.Persp1 == 0 &&
			totalMatrix.Persp2 == 1 && canvas.Context == null)
		{
			var paths = _outlines ??= new();
			var key = (icon, scale, strokeWidth);
			if (!paths.TryGetValue(key, out var outline))
			{
				if (paths.Count >= 192)
				{
					foreach (var old in paths.Values) old.Dispose();
					paths.Clear();
				}
				outline = paths[key] = paint.GetFillPath(path, scale);
			}
			paint.Style = SKPaintStyle.Fill;
			path = outline;
		}
		canvas.DrawPath(path, paint);
		canvas.Restore();
	}

	public static void DrawBatteryFill(SKCanvas canvas, float centerX, float centerY, float size, float fillWidth, SKColor color)
	{
		if (fillWidth <= 0f)
		{
			return;
		}
		float iconScale = size / 24f;
		SKPoint origin = new SKPoint(centerX - size / 2f, centerY - size / 2f);
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX == 0f && totalMatrix.SkewY == 0f && totalMatrix.ScaleX > 0f && totalMatrix.ScaleY > 0f)
		{
			SKPoint deviceOrigin = totalMatrix.MapPoint(origin);
			float snapWeight = 1f - _pixelSnap;
			origin.X += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.X) - deviceOrigin.X) / totalMatrix.ScaleX;
			origin.Y += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.Y) - deviceOrigin.Y) / totalMatrix.ScaleY;
		}
		SKPaint paint = ThreadPaint;
		paint.Color = color;
		paint.Style = SKPaintStyle.Fill;
		canvas.Save();
		canvas.Translate(origin.X, origin.Y);
		canvas.Scale(iconScale);
		canvas.DrawRoundRect(SKRect.Create(4.5f, 9.5f, fillWidth, 5f), 0.8f, 0.8f, paint);
		canvas.Restore();
	}

	public static void DrawCenteredIcon(SKCanvas canvas, LucideIcon icon, float centerX, float centerY, float size, SKColor color, bool filled = false)
	{
		DrawIconInBounds(canvas, icon, SKRect.Create(centerX - size / 2f, centerY - size / 2f, size, size), color, filled);
	}

	private static SKPath GetIconPath(LucideIcon icon)
	{
		lock (_cacheLock)
		{
			if (_iconPathCache.TryGetValue(icon, out SKPath? cached))
			{
				return cached;
			}
			SKPath path = BuildIconPath(GetIconCommands(icon));
			_ = path.Bounds;
			_ = path.TightBounds;
			_iconPathCache[icon] = path;
			return path;
		}
	}

	private static string[] GetIconCommands(LucideIcon icon)
	{
		return icon switch
		{
			LucideIcon.Music => new string[3]
			{
				"p:M9 18V5l12-2v13",
				"c:6,18,3",
				"c:18,16,3"
			},
			LucideIcon.Folder => new string[1] { "p:M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z" },
			LucideIcon.Clipboard => new string[2]
			{
				"r:8,2,8,4,1",
				"p:M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2"
			},
			LucideIcon.LayoutGrid => new string[4]
			{
				"r:3,3,7,7,1",
				"r:14,3,7,7,1",
				"r:14,14,7,7,1",
				"r:3,14,7,7,1"
			},
			LucideIcon.Sliders => new string[9]
			{
				"l:21,4,14,4",
				"l:10,4,3,4",
				"l:21,12,12,12",
				"l:8,12,3,12",
				"l:21,20,16,20",
				"l:12,20,3,20",
				"l:14,2,14,6",
				"l:8,10,8,14",
				"l:16,18,16,22"
			},
			LucideIcon.Smartphone => new string[2]
			{
				"r:5,2,14,20,2",
				"p:M12 18h.01"
			},
			LucideIcon.Mic => new string[3]
			{
				"p:M12 2a3 3 0 0 0-3 3v7a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3Z",
				"p:M19 10v2a7 7 0 0 1-14 0v-2",
				"l:12,19,12,22"
			},
			LucideIcon.MicOff => new string[6]
			{
				"l:2,2,22,22",
				"p:M18.89 13.23A7.12 7.12 0 0 0 19 12v-2",
				"p:M5 10v2a7 7 0 0 0 12 5",
				"p:M15 9.34V5a3 3 0 0 0-5.68-1.33",
				"p:M9 9v3a3 3 0 0 0 5.12 2.12",
				"l:12,19,12,22"
			},
			LucideIcon.Globe => new string[3]
			{
				"c:12,12,10",
				"p:M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20",
				"p:M2 12h20"
			},
			LucideIcon.Settings => new string[4]
			{
				"p:M20 7h-9",
				"p:M14 17H5",
				"c:17,17,3",
				"c:7,7,3"
			},
			LucideIcon.Play => new string[1] { "pg:6,3 20,12 6,21" },
			LucideIcon.Pause => new string[2]
			{
				"r:14,4,4,16,1",
				"r:6,4,4,16,1"
			},
			LucideIcon.SkipBack => new string[2]
			{
				"pg:19,20 9,12 19,4",
				"l:5,19,5,5"
			},
			LucideIcon.SkipForward => new string[2]
			{
				"pg:5,4 15,12 5,20",
				"l:19,5,19,19"
			},
			LucideIcon.Volume => new string[3]
			{
				"p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z",
				"p:M16 9a5 5 0 0 1 0 6",
				"p:M19.364 18.364a9 9 0 0 0 0-12.728"
			},
			LucideIcon.Volume1 => new string[2]
			{
				"p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z",
				"p:M16 9a5 5 0 0 1 0 6"
			},
			LucideIcon.VolumeX => new string[3]
			{
				"p:M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z",
				"l:22,9,16,15",
				"l:16,9,22,15"
			},
			LucideIcon.Sun => new string[9]
			{
				"c:12,12,4",
				"p:M12 2v2",
				"p:M12 20v2",
				"p:m4.93 4.93 1.41 1.41",
				"p:m17.66 17.66 1.41 1.41",
				"p:M2 12h2",
				"p:M20 12h2",
				"p:m6.34 17.66-1.41 1.41",
				"p:m19.07 4.93-1.41 1.41"
			},
			LucideIcon.Wifi => new string[4]
			{
				"p:M12 20h.01",
				"p:M2 8.82a15 15 0 0 1 20 0",
				"p:M5 12.859a10 10 0 0 1 14 0",
				"p:M8.5 16.429a5 5 0 0 1 7 0"
			},
			LucideIcon.WifiOff => new string[7]
			{
				"p:M12 20h.01",
				"p:M8.5 16.429a5 5 0 0 1 7 0",
				"p:M5 12.859a10 10 0 0 1 5.17-2.69",
				"p:M19 12.859a10 10 0 0 0-2.007-1.523",
				"p:M2 8.82a15 15 0 0 1 4.177-2.643",
				"p:M22 8.82a15 15 0 0 0-11.288-3.764",
				"l:2,2,22,22"
			},
			LucideIcon.WifiHigh => new string[3]
			{
				"p:M12 20h.01",
				"p:M5 12.859a10 10 0 0 1 14 0",
				"p:M8.5 16.429a5 5 0 0 1 7 0"
			},
			LucideIcon.WifiLow => new string[2]
			{
				"p:M12 20h.01",
				"p:M8.5 16.429a5 5 0 0 1 7 0"
			},
			LucideIcon.EthernetPort => new string[5]
			{
				"p:m15 20 3-3h2a2 2 0 0 0 2-2V6a2 2 0 0 0-2-2H4a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h2l3 3z",
				"p:M6 8v1",
				"p:M10 8v1",
				"p:M14 8v1",
				"p:M18 8v1"
			},
			LucideIcon.Bluetooth => new string[1] { "p:m7 7 10 10-5 5V2l5 5L7 17" },
			LucideIcon.Moon => new string[1] { "p:M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z" },
			LucideIcon.Bell => new string[2]
			{
				"p:M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9",
				"p:M10.3 21a1.94 1.94 0 0 0 3.4 0"
			},
			LucideIcon.BellOff => new string[4]
			{
				"p:M8.7 3A6 6 0 0 1 18 8a21.3 21.3 0 0 0 .6 5",
				"p:M17 17H3s3-2 3-9a4.67 4.67 0 0 1 .3-1.7",
				"p:M10.3 21a1.94 1.94 0 0 0 3.4 0",
				"l:2,2,22,22"
			},
			LucideIcon.Battery => new string[2]
			{
				"r:2,7,16,10,2",
				"l:22,11,22,13"
			},
			LucideIcon.BatteryCharging => new string[4]
			{
				"p:M15 7h1a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2h-2",
				"p:M6 7H4a2 2 0 0 0-2 2v6a2 2 0 0 0 2 2h1",
				"p:m11 7-3 5h4l-3 5",
				"l:22,11,22,13"
			},
			LucideIcon.Headphones => new string[1] { "p:M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3" },
			LucideIcon.Phone => new string[1] { "p:M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z" },
			LucideIcon.Video => new string[2]
			{
				"p:m16 13 5.223 3.482a.5.5 0 0 0 .777-.416V7.87a.5.5 0 0 0-.752-.432L16 10.5",
				"r:2,6,14,12,2"
			},
			LucideIcon.Camera => new string[2]
			{
				"p:M14.5 4h-5L7 7H4a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V9a2 2 0 0 0-2-2h-3l-2.5-3z",
				"c:12,13,3"
			},
			LucideIcon.Monitor => new string[3]
			{
				"r:2,3,20,14,2",
				"l:8,21,16,21",
				"l:12,17,12,21"
			},
			LucideIcon.Gamepad => new string[5]
			{
				"l:6,11,10,11",
				"l:8,9,8,13",
				"l:15,12,15.01,12",
				"l:18,10,18.01,10",
				"p:M17.32 5H6.68a4 4 0 0 0-3.978 3.59C2.604 9.416 2 14.456 2 16a3 3 0 0 0 3 3c1 0 1.5-.5 2-1l1.414-1.414A2 2 0 0 1 9.828 16h4.344a2 2 0 0 1 1.414.586L17 18c.5.5 1 1 2 1a3 3 0 0 0 3-3c0-1.545-.604-6.584-.685-7.258A4 4 0 0 0 17.32 5z"
			},
			LucideIcon.Mouse => new string[2]
			{
				"r:5,2,14,20,7",
				"p:M12 6v4"
			},
			LucideIcon.Keyboard => new string[9]
			{
				"p:M10 8h.01",
				"p:M12 12h.01",
				"p:M14 8h.01",
				"p:M16 12h.01",
				"p:M18 8h.01",
				"p:M6 8h.01",
				"p:M7 16h10",
				"p:M8 12h.01",
				"r:2,4,20,16,2"
			},
			LucideIcon.Info => new string[3]
			{
				"c:12,12,10",
				"p:M12 16v-4",
				"p:M12 8h.01"
			},
			LucideIcon.Terminal => new string[2]
			{
				"pl:4,17 10,11 4,5",
				"l:12,19,20,19"
			},
			LucideIcon.X => new string[2]
			{
				"p:M18 6 6 18",
				"p:m6 6 12 12"
			},
			LucideIcon.Check => new string[1] { "p:M20 6 9 17l-5-5" },
			LucideIcon.ListChecks => new string[5]
			{
				"p:m3 17 2 2 4-4",
				"p:m3 7 2 2 4-4",
				"p:M13 6h8",
				"p:M13 12h8",
				"p:M13 18h8"
			},
			LucideIcon.Plus => new string[2]
			{
				"p:M5 12h14",
				"p:M12 5v14"
			},
			LucideIcon.Upload => new string[3]
			{
				"p:M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4",
				"p:m17 8-5-5-5 5",
				"p:M12 3v12"
			},
			LucideIcon.Download => new string[3]
			{
				"p:M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4",
				"p:m7 10 5 5 5-5",
				"p:M12 15V3"
			},
			LucideIcon.Copy => new string[2]
			{
				"r:8,8,14,14,2",
				"p:M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2"
			},
			LucideIcon.Pin => new string[2]
			{
				"p:M12 17v5",
				"p:M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z"
			},
			LucideIcon.File => new string[2]
			{
				"p:M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z",
				"p:M14 2v4a2 2 0 0 0 2 2h4"
			},
			LucideIcon.Image => new string[3]
			{
				"r:3,3,18,18,2",
				"c:9,9,2",
				"p:m21 15-3.09-3.09a2 2 0 0 0-2.82 0L6 21"
			},
			LucideIcon.Trash => new string[5]
			{
				"p:M3 6h18",
				"p:M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6",
				"p:M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2",
				"l:10,11,10,17",
				"l:14,11,14,17"
			},
			LucideIcon.Refresh => new string[4]
			{
				"p:M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8",
				"p:M21 3v5h-5",
				"p:M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16",
				"p:M8 16H3v5"
			},
			LucideIcon.Scissors => new string[5]
			{
				"c:6,6,3",
				"p:M8.12 8.12 12 12",
				"p:M20 4 8.12 15.88",
				"c:6,18,3",
				"p:M14.8 14.8 20 20"
			},
			LucideIcon.Record => new string[2]
			{
				"c:12,12,10",
				"c:12,12,4"
			},
			LucideIcon.Message => new string[1] { "p:M7.9 20A9 9 0 1 0 4 16.1L2 22Z" },
			LucideIcon.Calendar => new string[4]
			{
				"p:M8 2v4",
				"p:M16 2v4",
				"r:3,4,18,18,2",
				"p:M3 10h18"
			},
			LucideIcon.Clock => new string[2]
			{
				"c:12,12,10",
				"pl:12,6 12,12 16,14"
			},
			LucideIcon.Timer => new string[3]
			{
				"l:10,2,14,2",
				"l:12,14,15,11",
				"c:12,14,8"
			},
			LucideIcon.CloudSun => new string[6]
			{
				"p:M12 2v2",
				"p:m4.93 4.93 1.41 1.41",
				"p:M20 12h2",
				"p:m19.07 4.93-1.41 1.41",
				"p:M15.947 12.65a4 4 0 0 0-5.925-4.128",
				"p:M13 22H7a5 5 0 1 1 4.9-6H13a3 3 0 0 1 0 6Z"
			},
			LucideIcon.CloudMoon => new string[2]
			{
				"p:M13 16a3 3 0 0 1 0 6H7a5 5 0 1 1 4.9-6Z",
				"p:M18.376 14.512a6 6 0 0 0 3.461-4.127c.148-.625-.659-.97-1.248-.714a4 4 0 0 1-5.259-5.26c.255-.589-.09-1.395-.716-1.248a6 6 0 0 0-4.594 5.36"
			},
			LucideIcon.Cpu => new string[10]
			{
				"r:4,4,16,16,2",
				"r:9,9,6,6,0",
				"p:M15 2v2",
				"p:M15 20v2",
				"p:M2 15h2",
				"p:M2 9h2",
				"p:M20 15h2",
				"p:M20 9h2",
				"p:M9 2v2",
				"p:M9 20v2"
			},
			LucideIcon.Zap => new string[1] { "p:M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z" },
			LucideIcon.Eye => new string[2]
			{
				"p:M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0",
				"c:12,12,3"
			},
			LucideIcon.ExternalLink => new string[3]
			{
				"p:M15 3h6v6",
				"p:M10 14 21 3",
				"p:M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"
			},
			LucideIcon.ArrowLeft => new string[2]
			{
				"p:m12 19-7-7 7-7",
				"p:M19 12H5"
			},
			LucideIcon.ArrowRight => new string[2]
			{
				"p:M5 12h14",
				"p:m12 5 7 7-7 7"
			},
			LucideIcon.Search => new string[2]
			{
				"c:11,11,8",
				"p:m21 21-4.3-4.3"
			},
			LucideIcon.Lock => new string[2]
			{
				"r:3,11,18,11,2",
				"p:M7 11V7a5 5 0 0 1 10 0v4"
			},
			LucideIcon.Power => new string[2]
			{
				"p:M12 2v10",
				"p:M18.4 6.6a9 9 0 1 1-12.77.04"
			},
			LucideIcon.ChevronRight => new string[1] { "p:m9 18 6-6-6-6" },
			LucideIcon.ChevronDown => new string[1] { "p:m6 9 6 6 6-6" },
			LucideIcon.Pip => new string[5]
			{
				"p:M2 10h6V4",
				"p:m2 4 6 6",
				"p:M21 10V7a2 2 0 0 0-2-2h-7",
				"p:M3 14v2a2 2 0 0 0 2 2h3",
				"r:12,14,10,7,1"
			},
			LucideIcon.Radio => new string[5]
			{
				"p:M4.9 19.1C1 15.2 1 8.8 4.9 4.9",
				"p:M7.8 16.2c-2.3-2.3-2.3-6.1 0-8.5",
				"c:12,12,2",
				"p:M16.2 7.8c2.3 2.3 2.3 6.1 0 8.5",
				"p:M19.1 4.9C23 8.8 23 15.1 19.1 19"
			},
			LucideIcon.PictureInPicture => new string[2]
			{
				"p:M21 9V6a2 2 0 0 0-2-2H4a2 2 0 0 0-2 2v10c0 1.1.9 2 2 2h4",
				"r:12,13,10,7,2"
			},
			LucideIcon.Puzzle => new string[1] { IconPaths.Puzzle },
			LucideIcon.AppWindow => new string[4]
			{
				"r:2,4,20,16,2",
				"p:M10 4v4",
				"p:M2 8h20",
				"p:M6 4v4"
			},
			LucideIcon.PanelBottom => new string[2]
			{
				"r:3,3,18,18,2",
				"p:M3 15h18"
			},
			LucideIcon.LogOut => new string[3]
			{
				"p:M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4",
				"p:m16 17 5-5-5-5",
				"l:21,12,9,12"
			},
			LucideIcon.Calculator => new string[10]
			{
				"r:4,2,16,20,2",
				"l:8,6,16,6",
				"l:16,14,16,18",
				"p:M16 10h.01",
				"p:M12 10h.01",
				"p:M8 10h.01",
				"p:M12 14h.01",
				"p:M8 14h.01",
				"p:M12 18h.01",
				"p:M8 18h.01"
			},
			LucideIcon.Banknote => new string[3]
			{
				"r:2,6,20,12,2",
				"c:12,12,2",
				"p:M6 12h.01M18 12h.01"
			},
			LucideIcon.Wind => new string[3]
			{
				"p:M12.8 19.6A2 2 0 1 0 14 16H2",
				"p:M17.5 8a2.5 2.5 0 1 1 2 4H2",
				"p:M9.8 4.4A2 2 0 1 1 11 8H2"
			},
			LucideIcon.Sunrise => new string[8]
			{
				"p:M12 2v8",
				"p:m4.93 10.93 1.41 1.41",
				"p:M2 18h2",
				"p:M20 18h2",
				"p:m19.07 10.93-1.41 1.41",
				"p:M22 22H2",
				"p:m8 6 4-4 4 4",
				"p:M16 18a4 4 0 0 0-8 0"
			},
			LucideIcon.Sunset => new string[8]
			{
				"p:M12 10V2",
				"p:m4.93 10.93 1.41 1.41",
				"p:M2 18h2",
				"p:M20 18h2",
				"p:m19.07 10.93-1.41 1.41",
				"p:M22 22H2",
				"p:m16 6-4 4-4-4",
				"p:M16 18a4 4 0 0 0-8 0"
			},
			LucideIcon.Hourglass => new string[4]
			{
				"p:M5 22h14",
				"p:M5 2h14",
				"p:M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22",
				"p:M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2"
			},
			LucideIcon.Activity => new string[1] { "p:M22 12h-2.48a2 2 0 0 0-1.93 1.46l-2.35 8.36a.25.25 0 0 1-.48 0L9.24 2.18a.25.25 0 0 0-.48 0l-2.35 8.36A2 2 0 0 1 4.49 12H2" },
			LucideIcon.Pencil => new string[2]
			{
				"p:M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z",
				"p:m15 5 4 4"
			},
			LucideIcon.Palette => new string[5]
			{
				"c:13.5,6.5,.5",
				"c:17.5,10.5,.5",
				"c:8.5,7.5,.5",
				"c:6.5,12.5,.5",
				"p:M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10c.926 0 1.648-.746 1.648-1.688 0-.437-.18-.835-.437-1.125-.29-.289-.438-.652-.438-1.125a1.64 1.64 0 0 1 1.668-1.668h1.996c3.051 0 5.555-2.503 5.555-5.554C21.965 6.012 17.461 2 12 2z"
			},
			LucideIcon.Type => new string[3]
			{
				"p:M12 4v16",
				"p:M4 7V5a1 1 0 0 1 1-1h14a1 1 0 0 1 1 1v2",
				"p:M9 20h6"
			},
			LucideIcon.Rocket => new string[4]
			{
				"p:M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z",
				"p:m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z",
				"p:M9 12H4s.55-3.03 2-4c1.62-1.08 5 0 5 0",
				"p:M12 15v5s3.03-.55 4-2c1.08-1.62 0-5 0-5"
			},
			LucideIcon.Gear => new string[2]
			{
				IconPaths.Gear,
				"c:12,12,3"
			},
			LucideIcon.GripHorizontal => new string[6]
			{
				"c:12,9,1",
				"c:19,9,1",
				"c:5,9,1",
				"c:12,15,1",
				"c:19,15,1",
				"c:5,15,1"
			},
			LucideIcon.Gauge => new string[2]
			{
				"p:m12 14 4-4",
				"p:M3.34 19a10 10 0 1 1 17.32 0"
			},
			LucideIcon.AlertTriangle => new string[3]
			{
				"p:m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3",
				"p:M12 9v4",
				"p:M12 17h.01"
			},
			LucideIcon.TrendingUp => new string[2]
			{
				"pl:22,7 13.5,15.5 8.5,10.5 2,17",
				"pl:16,7 22,7 22,13"
			},
			LucideIcon.Cloud => new string[1] { "p:M17.5 19H9a7 7 0 1 1 6.71-9h1.79a4.5 4.5 0 1 1 0 9Z" },
			LucideIcon.CloudRain => new string[4]
			{
				"p:M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242",
				"p:M16 14v6",
				"p:M8 14v6",
				"p:M12 16v6"
			},
			LucideIcon.CloudSnow => new string[7]
			{
				"p:M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242",
				"p:M8 15h.01",
				"p:M8 19h.01",
				"p:M12 17h.01",
				"p:M12 21h.01",
				"p:M16 15h.01",
				"p:M16 19h.01"
			},
			LucideIcon.CloudLightning => new string[2]
			{
				"p:M6 16.326A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 .5 8.973",
				"p:m13 12-3 5h4l-3 5"
			},
			LucideIcon.CloudFog => new string[3]
			{
				"p:M4 14.899A7 7 0 1 1 15.71 8h1.79a4.5 4.5 0 0 1 2.5 8.242",
				"p:M16 17H7",
				"p:M17 21H9"
			},
			LucideIcon.Minus => new string[1] { "p:M5 12h14" },
			LucideIcon.Reply => new string[2]
			{
				"p:M20 18v-2a4 4 0 0 0-4-4H4",
				"p:m9 17-5-5 5-5"
			},
			LucideIcon.Square => new string[1] { "r:4,4,16,16,2" },
			LucideIcon.SquarePen => new string[2]
			{
				"p:M12 3H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-7",
				"p:M18.375 2.625a1 1 0 0 1 3 3l-9.013 9.014a2 2 0 0 1-.853.505l-2.873.84a.5.5 0 0 1-.62-.62l.84-2.873a2 2 0 0 1 .506-.852z"
			},
			LucideIcon.ChevronLeft => new string[1] { "p:m15 18-6-6 6-6" },
			LucideIcon.GalleryHorizontal => new string[3]
			{
				"p:M2 3v18",
				"r:6,3,12,18,2",
				"p:M22 3v18"
			},
			LucideIcon.ChevronUp => new string[1] { "p:m18 15-6-6-6 6" },
			LucideIcon.Bookmark => new string[1] { "p:m19 21-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v16z" },
			LucideIcon.ArrowBigUpDash => new string[2]
			{
				"p:M9 19h6",
				"p:M9 15v-3H5l7-7 7 7h-4v3H9z"
			},
			LucideIcon.Hash => new string[4]
			{
				"l:4,9,20,9",
				"l:4,15,20,15",
				"l:10,3,8,21",
				"l:16,3,14,21"
			},
			LucideIcon.ArrowDownUp => new string[4]
			{
				"p:m3 16 4 4 4-4",
				"p:M7 20V4",
				"p:m21 8-4-4-4 4",
				"p:M17 4v16"
			},
			_ => new string[1] { "c:12,12,9" },
		};
	}

	private static SKPath BuildIconPath(string[] commands)
	{
		using var builder = new SKPathBuilder();
		foreach (string command in commands)
		{
			int separator = command.IndexOf(':');
			string kind = command[..separator];
			string data = command[(separator + 1)..];
			switch (kind)
			{
				case "p":
					using (var svg = SKPath.ParseSvgPathData(data)) builder.AddPath(svg);
					break;
				case "c":
					var circle = ParseCoordinates(data);
					builder.AddCircle(circle[0], circle[1], circle[2]);
					break;
				case "r":
					var rect = ParseCoordinates(data);
					builder.AddRoundRect(SKRect.Create(rect[0], rect[1], rect[2], rect[3]), rect[4], rect[4]);
					break;
				case "l":
					var line = ParseCoordinates(data);
					builder.MoveTo(line[0], line[1]);
					builder.LineTo(line[2], line[3]);
					break;
				case "pl":
				case "pg":
					var points = data.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ParseCoordinates).ToArray();
					builder.MoveTo(points[0][0], points[0][1]);
					for (int i = 1; i < points.Length; i++) builder.LineTo(points[i][0], points[i][1]);
					if (kind == "pg") builder.Close();
					break;
			}
		}
		return builder.Detach();
	}

	private static float[] ParseCoordinates(string coordinates)
	{
		return (from s in coordinates.Split(',')
				select float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
	}
}
