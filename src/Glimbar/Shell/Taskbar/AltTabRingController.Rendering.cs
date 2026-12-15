using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Core.UiSupport;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController
{
	private const float BackdropOpacity = 0.55f;
	private readonly TextShaperCache _textShaper;
	private readonly SKFont _titleFont;
	private readonly SKFont _cardFont;
	private FrameTally _frameTally;
	private static int s_degradedLogCount;
	private const int MaxDegradedLogs = 5;
	private static readonly bool DebugFrames = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
	private long _lastFrameTimestamp;
	private static readonly string DrawOptions = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_DRAW") ?? "";
	private static readonly bool DisableShadows = DrawOptions.Contains("noshadow", StringComparison.Ordinal);
	private static readonly bool DisableClipping = DrawOptions.Contains("noclip", StringComparison.Ordinal);
	private const float ShadowPaddingDip = 18f;
	private const float ShadowOffsetDip = 14f;
	private const int ShadowTextureSize = 96;
	private SKShader? _shadowShader;
	private static readonly ushort[] ShadowIndices = TextureRegion.QuadIndices.ToArray();
	private const long RecoveryIntervalMilliseconds = 1000L;
	private long _nextRecoveryTick;
	private int _recoveryFailures;

	public bool TryRenderFrame()
	{
		if (!_visible || !NeedsRedraw())
		{
			return false;
		}
		double redrawLatencyMs = Stopwatch.GetElapsedTime(_redrawRequestedAt).TotalMilliseconds;
		SetNeedsRedraw(false);
		_picturesChanged = false;
		try
		{
			UpdateLiveThumbnail();
			_renderer.RenderFrame(DrawRingCards, null);
			if (_renderer.LastFrameSkipped)
			{
				SetNeedsRedraw(true);
			}
			else
			{
				long timestamp = Stopwatch.GetTimestamp();
				_frameTally = _frameTally.AddFrame(_renderer.GetTotalRenderMilliseconds());
				double frameIntervalMs = ((_lastFrameTimestamp == 0L) ? 0.0 : Stopwatch.GetElapsedTime(_lastFrameTimestamp, timestamp).TotalMilliseconds);
				if (frameIntervalMs > 0.0)
				{
					_frameTally = _frameTally.AddStall(frameIntervalMs);
				}
				if (DebugFrames && _selecting && frameIntervalMs > 250.0)
				{
					AppLogger.Log($"Alt+Tab ring: no frame for {frameIntervalMs:0} ms while open (this one asked for {redrawLatencyMs:0} ms before; {MathF.Abs(_targetIndex - _animatedIndex):0.000} of a card still to turn)");
				}
				_lastFrameTimestamp = timestamp;
			}
			return !_renderer.LastFrameSkipped;
		}
		catch (Exception exception)
		{
			SetNeedsRedraw(true);
			if (_renderer.IsDeviceLost())
			{
				RecoverGraphicsDevice();
			}
			else
			{
				AppLogger.Log("Alt+Tab ring: frame failed: " + exception.Message);
			}
			return false;
		}
	}

	private void LogFrameStatistics()
	{
		FrameTally tally = _frameTally;
		_frameTally = FrameTally.Empty;
		_lastFrameTimestamp = 0L;
		if (tally.Count != 0 && (DebugFrames || (tally.IsDegraded(_refreshRate) && s_degradedLogCount++ < MaxDegradedLogs)))
		{
			AppLogger.Log($"Alt+Tab ring: {tally.Describe()} ({SwitcherStyle}, {_windows.Count} windows, {_monitorBounds.Width}x{_monitorBounds.Height} at {_refreshRate:0} Hz, {(_renderer.UsesSoftwareAdapter ? "the processor draws" : "the graphics card draws")}; last frame: {_renderer.DescribeFrameTimings()})");
		}
	}

	private void DrawRingCards(SKCanvas canvas)
	{
		float width = _monitorBounds.Width;
		float height = _monitorBounds.Height;
		canvas.Clear(SKColors.Black.WithAlpha((byte)(255f * BackdropOpacity * _opacity)));
		List<(float, float)> sizes = _windows.Select((RingWindow window) => (Width: window.Width, Height: window.Height)).ToList();
		IReadOnlyList<SwitcherCard> cards = SwitcherLayout.BuildCards(SwitcherStyle, sizes, _animatedIndex, width, height);
		Dictionary<nint, CachedIconBitmap> pictures;
		using (_cacheLock.EnterScope())
		{
			pictures = new Dictionary<nint, CachedIconBitmap>(_pictures);
		}
		using SKPaint shadowPaint = new SKPaint
		{
			Shader = (_shadowShader ?? (_shadowShader = CreateShadowShader()))
		};
		foreach (SwitcherCard card in cards)
		{
			RingWindow window = _windows[card.Index];
			float alpha = _opacity * card.Alpha;
			using SKPath path = CreateCardPath(card.Corners);
			if (!ShouldSkipShadow())
			{
				DrawCardShadow(canvas, card, shadowPaint, alpha);
			}
			if (pictures.TryGetValue(window.Handle, out var picture))
			{
				DrawCardPicture(canvas, picture.GetImage(CardGeometry.ComputeCardWidth(card.Corners)), card, alpha);
			}
			else
			{
				DrawPlaceholderCard(canvas, window, card, alpha);
			}
			if (card.Light < 1f)
			{
				using SKPaint paint = new SKPaint
				{
					Color = SKColors.Black.WithAlpha((byte)(255f * (1f - card.Light) * alpha)),
					IsAntialias = true
				};
				canvas.DrawPath(path, paint);
			}
			if (card.Index == GetSelectedIndex() && MathF.Abs(_targetIndex - _animatedIndex) < 0.35f)
			{
				using SKPaint outline = new SKPaint
				{
					Color = SKColors.White.WithAlpha((byte)(176f * alpha)),
					IsAntialias = true,
					Style = SKPaintStyle.Stroke,
					StrokeWidth = 2f * _dpiScale
				};
				canvas.DrawPath(path, outline);
			}
		}
		DrawSelectedTitle(canvas, width, height);
	}

	private static SKShader CreateShadowShader()
	{
		float sigma = 8f;
		float padding = 3f * sigma;
		using SKSurface surface = SKSurface.Create(new SKImageInfo(ShadowTextureSize, ShadowTextureSize, SKColorType.Bgra8888, SKAlphaType.Premul));
		using SKMaskFilter maskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
		using SKPaint paint = new SKPaint
		{
			Color = SKColors.Black,
			IsAntialias = true,
			MaskFilter = maskFilter
		};
		surface.Canvas.DrawRect(SKRect.Create(padding, padding, ShadowTextureSize - 2f * padding, ShadowTextureSize - 2f * padding), paint);
		using SKImage image = surface.Snapshot();
		return image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
	}

	private void DrawCardShadow(SKCanvas canvas, SwitcherCard card, SKPaint paint, float alpha)
	{
		(float, float, float, float)[] shadow = TextureRegion.BuildVertices(card.Corners, ShadowPaddingDip * _dpiScale);
		using SKVertices vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, Array.ConvertAll(shadow, ((float X, float Y, float U, float V) positionRect) => new SKPoint(positionRect.X, positionRect.Y + ShadowOffsetDip * _dpiScale)), Array.ConvertAll(shadow, ((float X, float Y, float U, float V) sizeRect) => new SKPoint(sizeRect.U * ShadowTextureSize, sizeRect.V * ShadowTextureSize)), null, ShadowIndices);
		paint.Color = SKColors.Black.WithAlpha((byte)(112f * alpha));
		canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
	}

	private bool ShouldSkipShadow() => _renderer.UsesSoftwareAdapter || DisableShadows;

	private static SKPath CreateCardPath(IReadOnlyList<(float X, float Y)> corners)
	{
		using var path = new SKPathBuilder();
		path.MoveTo(corners[0].X, corners[0].Y);
		for (int index = 1; index < 4; index++)
		{
			path.LineTo(corners[index].X, corners[index].Y);
		}
		path.Close();
		return path.Detach();
	}

	private void DrawCardPicture(SKCanvas canvas, SKImage image, SwitcherCard card, float alpha)
	{
		ProjectiveTransform transform = ProjectiveTransform.FromQuad(image.Width, image.Height, card.Corners);
		SKMatrix matrix = new SKMatrix(transform.ScaleX, transform.SkewX, transform.TransX, transform.SkewY, transform.ScaleY, transform.TransY, transform.Persp0, transform.Persp1, transform.Persp2);
		canvas.Save();
		canvas.Concat(in matrix);
		float radius = 12f * (float)image.Width / MathF.Max(1f, card.Corners[1].X - card.Corners[0].X) * _dpiScale;
		if (!DisableClipping)
		{
			using var clip = new SKRoundRect(SKRect.Create(image.Width, image.Height), radius);
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
		}
		using SKPaint paint = new SKPaint
		{
			Color = SKColors.White.WithAlpha((byte)(255f * alpha))
		};
		bool downsample = CardGeometry.ComputeCardWidth(card.Corners) < (float)image.Width * 0.5f;
		canvas.DrawImage(image, 0f, 0f, new SKSamplingOptions(SKFilterMode.Linear, downsample ? SKMipmapMode.Linear : SKMipmapMode.None), paint);
		canvas.Restore();
	}

	private void DrawPlaceholderCard(SKCanvas canvas, RingWindow window, SwitcherCard card, float alpha)
	{
		ProjectiveTransform transform = ProjectiveTransform.FromQuad(800f, 500f, card.Corners);
		SKMatrix matrix = new SKMatrix(transform.ScaleX, transform.SkewX, transform.TransX, transform.SkewY, transform.ScaleY, transform.TransY, transform.Persp0, transform.Persp1, transform.Persp2);
		canvas.Save();
		canvas.Concat(in matrix);
		using SKPaint paint = new SKPaint
		{
			Color = new SKColor(38, 38, 43).WithAlpha((byte)(255f * alpha)),
			IsAntialias = true
		};
		canvas.DrawRoundRect(SKRect.Create(800f, 500f), 22f, 22f, paint);
		SKImage? icon = null;
		string? program = window.Program;
		if (program != null)
		{
			using (_cacheLock.EnterScope())
			{
				_appIcons.TryGetValue(program, out icon);
			}
		}
		using SKPaint foregroundPaint = new SKPaint
		{
			Color = SKColors.White.WithAlpha((byte)(230f * alpha)),
			IsAntialias = true
		};
		if (icon != null)
		{
			canvas.DrawImage(icon, SKRect.Create(336f, 150f, 128f, 128f), new SKSamplingOptions(SKCubicResampler.Mitchell), foregroundPaint);
		}
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(window.Title, _cardFont, 720f), 400f, 340f, SKTextAlign.Center, _cardFont, foregroundPaint);
		canvas.Restore();
	}

	private void DrawSelectedTitle(SKCanvas canvas, float width, float height)
	{
		if (_windows.Count == 0)
		{
			return;
		}
		string title = _windows[GetSelectedIndex()].Title;
		_titleFont.Size = 22f * _dpiScale;
		using SKPaint paint = new SKPaint
		{
			Color = SKColors.White.WithAlpha((byte)(242f * _opacity)),
			IsAntialias = true
		};
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(title, _titleFont, width * 0.6f), width / 2f, height * 0.9f, SKTextAlign.Center, _titleFont, paint);
	}

	public void CheckForAdapterChange()
	{
		if (!_initialized || _visible)
		{
			return;
		}
		string? adapter = _renderer.GetPreferredAdapterChange();
		if (adapter == null)
		{
			return;
		}
		try
		{
			_renderer.SwitchAdapter(adapter);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Graphics: the Alt+Tab ring could not move to its screen's chip yet: " + exception.Message);
		}
	}

	private void RecoverGraphicsDevice()
	{
		long tickCount = Environment.TickCount64;
		if (tickCount < _nextRecoveryTick)
		{
			return;
		}
		_nextRecoveryTick = tickCount + RecoveryIntervalMilliseconds;
		try
		{
			_renderer.RecreateDevice();
			if (_recoveryFailures > 0)
			{
				AppLogger.Log($"Alt+Tab ring: graphics device back after {_recoveryFailures} failed tries");
			}
			_recoveryFailures = 0;
		}
		catch (Exception exception)
		{
			if (_recoveryFailures++ % 30 == 0)
			{
				AppLogger.Log($"Alt+Tab ring: graphics device not back yet ({_recoveryFailures} tries): " + exception.Message);
			}
		}
	}
}
