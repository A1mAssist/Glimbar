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
	private readonly List<(float Width, float Height)> _cardSizes = new(16);
	private IReadOnlyList<SwitcherCard> _drawnCards = [];
	private readonly Dictionary<nint, CachedIconBitmap> _framePictures = new();
	private readonly (float X, float Y, float U, float V)[] _shadowVertices = new (float, float, float, float)[16];
	private readonly SKPoint[] _shadowPositions = new SKPoint[16];
	private readonly SKPoint[] _shadowTextureCoordinates = new SKPoint[16];
	private readonly SKPaint _shadowPaint = new();
	private readonly SKPaint _darkenPaint = new() { IsAntialias = true };
	private readonly SKPaint _outlinePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
	private readonly SKPaint _picturePaint = new();
	private readonly SKPaint _placeholderBackgroundPaint = new() { IsAntialias = true };
	private readonly SKPaint _placeholderForegroundPaint = new() { IsAntialias = true };
	private readonly SKPaint _selectedTitlePaint = new() { IsAntialias = true };
	private readonly SKPath _cardPath = new();
	private readonly SKRoundRect _pictureClip = new();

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

	internal static (float Width, float Height) FitCardSize(RingWindow window, int sourceWidth, int sourceHeight)
	{
		// Window placement limits the size, but only the pixels tell us the aspect before projection.
		var bounds = SKRectI.Create((int)window.Width, (int)window.Height);
		var fit = MonitorWorkAreaQuery.FitSource(bounds, sourceWidth, sourceHeight);
		return (fit.Width, fit.Height);
	}

	private IReadOnlyList<SwitcherCard> BuildCards() => SwitcherLayout.BuildCards(
		SwitcherStyle, _cardSizes, _animatedIndex, _monitorBounds.Width, _monitorBounds.Height);

	private IReadOnlyList<SwitcherCard> PrepareFrameCards()
	{
		int selected = GetSelectedIndex();
		bool live = _selecting && _windows.Count > 0 && MathF.Abs(_targetIndex - _animatedIndex) < 0.001f
			&& SwitcherStyle != SwitcherLayout.FlipStyleName;
		using (_cacheLock.EnterScope())
		{
			if (live && _blankThumbnails.Contains(_windows[selected].Handle)) live = false;
			_framePictures.Clear();
			foreach ((nint handle, CachedIconBitmap picture) in _pictures)
			{
				_framePictures[handle] = picture;
			}
		}
		_cardSizes.Clear();
		foreach (var window in _windows)
		{
			if (_framePictures.TryGetValue(window.Handle, out var picture))
				_cardSizes.Add(FitCardSize(window, picture.OriginalImage.Width, picture.OriginalImage.Height));
			else
				_cardSizes.Add((window.Width, window.Height));
		}
		if (live && TryLayoutLiveThumbnail(selected) is { } cards) return cards;
		if (_liveThumbnail.IsRegistered()) _liveThumbnail.ReleaseThumbnail();
		_liveThumbnailActive = false;
		return BuildCards();
	}

	private void DrawRingCards(SKCanvas canvas)
	{
		float width = _monitorBounds.Width;
		float height = _monitorBounds.Height;
		canvas.Clear(SKColors.Black.WithAlpha((byte)(255f * BackdropOpacity * _opacity)));
		var cards = PrepareFrameCards();
		_shadowPaint.Shader = _shadowShader ??= CreateShadowShader();
		foreach (SwitcherCard card in cards)
		{
			RingWindow window = _windows[card.Index];
			float alpha = _opacity * card.Alpha;
#pragma warning disable CS0618 // Reuse one native path instead of building one for every card.
			_cardPath.Rewind();
			_cardPath.MoveTo(card.Corners[0].X, card.Corners[0].Y);
			for (int cornerIndex = 1; cornerIndex < 4; cornerIndex++)
			{
				_cardPath.LineTo(card.Corners[cornerIndex].X, card.Corners[cornerIndex].Y);
			}
			_cardPath.Close();
#pragma warning restore CS0618
			if (!ShouldSkipShadow())
			{
				DrawCardShadow(canvas, card, _shadowPaint, alpha);
			}
			if (_framePictures.TryGetValue(window.Handle, out var picture))
			{
				DrawCardPicture(canvas, picture.GetImage(CardGeometry.ComputeCardWidth(card.Corners)), card, alpha);
			}
			else
			{
				DrawPlaceholderCard(canvas, window, card, alpha);
			}
			if (card.Light < 1f)
			{
				_darkenPaint.Color = SKColors.Black.WithAlpha((byte)(255f * (1f - card.Light) * alpha));
				canvas.DrawPath(_cardPath, _darkenPaint);
			}
			if (card.Index == GetSelectedIndex() && MathF.Abs(_targetIndex - _animatedIndex) < 0.35f)
			{
				_outlinePaint.Color = SKColors.White.WithAlpha((byte)(176f * alpha));
				_outlinePaint.StrokeWidth = 2f * _dpiScale;
				canvas.DrawPath(_cardPath, _outlinePaint);
			}
		}
		DrawSelectedTitle(canvas, width, height);
		_drawnCards = cards;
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
		FillShadowVertices(card.Corners);
		float shadowOffset = ShadowOffsetDip * _dpiScale;
		for (int index = 0; index < _shadowVertices.Length; index++)
		{
			(float x, float y, float u, float v) = _shadowVertices[index];
			_shadowPositions[index] = new SKPoint(x, y + shadowOffset);
			_shadowTextureCoordinates[index] = new SKPoint(u * ShadowTextureSize, v * ShadowTextureSize);
		}
		using SKVertices vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, _shadowPositions, _shadowTextureCoordinates, null, ShadowIndices);
		paint.Color = SKColors.Black.WithAlpha((byte)(112f * alpha));
		canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
	}

	private void FillShadowVertices(IReadOnlyList<(float X, float Y)> corners)
	{
		float slant = ShadowPaddingDip * _dpiScale;
		float edgeSlant = slant * TextureRegion.SlantMultiplier;
		Span<float> columnAt = stackalloc float[4];
		Span<float> columnU = stackalloc float[4];
		Span<float> rowAt = stackalloc float[4];
		Span<float> rowU = stackalloc float[4];
		FillEdgeIntersections((Distance(corners[0], corners[1]) + Distance(corners[3], corners[2])) * 0.5f, edgeSlant, columnAt, columnU);
		FillEdgeIntersections((Distance(corners[0], corners[3]) + Distance(corners[1], corners[2])) * 0.5f, edgeSlant, rowAt, rowU);
		for (int row = 0; row < 4; row++)
		{
			float y = rowAt[row];
			float v = rowU[row];
			for (int column = 0; column < 4; column++)
			{
				float x = columnAt[column];
				float u = columnU[column];
				float topLeft = (1f - x) * (1f - y);
				float topRight = x * (1f - y);
				float bottomRight = x * y;
				float bottomLeft = (1f - x) * y;
				_shadowVertices[row * 4 + column] = (
					topLeft * corners[0].X + topRight * corners[1].X + bottomRight * corners[2].X + bottomLeft * corners[3].X,
					topLeft * corners[0].Y + topRight * corners[1].Y + bottomRight * corners[2].Y + bottomLeft * corners[3].Y,
					u, v);
			}
		}
	}

	private static void FillEdgeIntersections(float length, float slant, Span<float> at, Span<float> inPicture)
	{
		length = MathF.Max(1f, length);
		float inset = MathF.Min(slant, length / 2f);
		float textureInset = (slant + inset) / (4f * slant);
		at[0] = (0f - slant) / length;
		inPicture[0] = 0f;
		at[1] = inset / length;
		inPicture[1] = textureInset;
		at[2] = 1f - inset / length;
		inPicture[2] = 1f - textureInset;
		at[3] = 1f + slant / length;
		inPicture[3] = 1f;
	}

	private static float Distance((float X, float Y) pointA, (float X, float Y) pointB)
	{
		return MathF.Sqrt((pointB.X - pointA.X) * (pointB.X - pointA.X) + (pointB.Y - pointA.Y) * (pointB.Y - pointA.Y));
	}

	private bool ShouldSkipShadow() => _renderer.UsesSoftwareAdapter || DisableShadows;

	private void DrawCardPicture(SKCanvas canvas, SKImage image, SwitcherCard card, float alpha)
	{
		var (width, height) = _cardSizes[card.Index];
		var frame = SKRect.Create(width, height);
		ProjectiveTransform transform = ProjectiveTransform.FromQuad(width, height, card.Corners);
		SKMatrix matrix = new SKMatrix(transform.ScaleX, transform.SkewX, transform.TransX, transform.SkewY, transform.ScaleY, transform.TransY, transform.Persp0, transform.Persp1, transform.Persp2);
		canvas.Save();
		canvas.Concat(in matrix);
		float radius = 12f * width / MathF.Max(1f, card.Corners[1].X - card.Corners[0].X) * _dpiScale;
		if (!DisableClipping)
		{
			_pictureClip.SetRect(frame, radius, radius);
			canvas.ClipRoundRect(_pictureClip, SKClipOperation.Intersect, antialias: true);
		}
		_picturePaint.Color = SKColors.White.WithAlpha((byte)(255f * alpha));
		bool downsample = CardGeometry.ComputeCardWidth(card.Corners) < (float)image.Width * 0.5f;
		// A stale snapshot can still be underneath a differently shaped live thumbnail.
		var destination = frame.AspectFit(new SKSize(image.Width, image.Height));
		canvas.DrawImage(image, destination, new SKSamplingOptions(SKFilterMode.Linear, downsample ? SKMipmapMode.Linear : SKMipmapMode.None), _picturePaint);
		canvas.Restore();
	}

	private void DrawPlaceholderCard(SKCanvas canvas, RingWindow window, SwitcherCard card, float alpha)
	{
		var (width, height) = _cardSizes[card.Index];
		float scale = MathF.Max(800f / width, 500f / height);
		var frame = SKRect.Create(width * scale, height * scale);
		ProjectiveTransform transform = ProjectiveTransform.FromQuad(frame.Width, frame.Height, card.Corners);
		SKMatrix matrix = new SKMatrix(transform.ScaleX, transform.SkewX, transform.TransX, transform.SkewY, transform.ScaleY, transform.TransY, transform.Persp0, transform.Persp1, transform.Persp2);
		canvas.Save();
		canvas.Concat(in matrix);
		_placeholderBackgroundPaint.Color = new SKColor(38, 38, 43).WithAlpha((byte)(255f * alpha));
		canvas.DrawRoundRect(frame, 22f, 22f, _placeholderBackgroundPaint);
		canvas.Translate(frame.MidX - 400f, frame.MidY - 250f);
		SKImage? icon = null;
		string? program = window.Program;
		if (program != null)
		{
			using (_cacheLock.EnterScope())
			{
				_appIcons.TryGetValue(program, out icon);
			}
		}
		_placeholderForegroundPaint.Color = SKColors.White.WithAlpha((byte)(230f * alpha));
		if (icon != null)
		{
			canvas.DrawImage(icon, SKRect.Create(336f, 150f, 128f, 128f), new SKSamplingOptions(SKCubicResampler.Mitchell), _placeholderForegroundPaint);
		}
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(window.Title, _cardFont, 720f), 400f, 340f, SKTextAlign.Center, _cardFont, _placeholderForegroundPaint);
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
		_selectedTitlePaint.Color = SKColors.White.WithAlpha((byte)(242f * _opacity));
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(title, _titleFont, width * 0.6f), width / 2f, height * 0.9f, SKTextAlign.Center, _titleFont, _selectedTitlePaint);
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
