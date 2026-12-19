using System;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class MediaPainter
{
	private readonly SKPaint _whiteOverlayPaint = new SKPaint();
	private SKShader? _albumHorizontalGradient;
	private SKShader? _albumBottomGradient;
	private SKRect _albumGradientBounds;
	private MediaBackdropPalette _backdropPalette;
	private MediaBackdropPalette _backdropTarget;
	private MediaPalette? _cachedPaletteSource;
	private MediaBackdropTone _cachedPaletteTone;
	private MediaBackdropPalette _cachedPaletteTarget;
	private bool _cachedPaletteValid;
	private MediaBackdropTone _backdropTone = MediaBackdropTone.Dark;
	private bool _backdropPaletteInitialized;
	private float _backdropReveal;
	private SKShader? _albumFieldBaseShader;
	private SKShader? _albumFieldKeyShader;
	private SKShader? _albumFieldCounterShader;
	private SKRect _albumFieldBounds;
	private SKRect _albumFieldArtworkBounds;
	private int _backdropPaletteVersion;
	private int _albumFieldPaletteVersion;
	private bool _albumFieldBuilt;
	private SKImage? _albumFieldSnapshot;
	private SKRectI _albumFieldSnapshotBounds;
	private readonly record struct TransitionBackdropKey(
		SKRect Bounds, SKRect OverlayBounds, SKRect ArtworkBounds, int PaletteVersion,
		MediaBackdropTone Tone, bool Light, float Scale);
	private SKImage? _transitionBackdropSnapshot;
	private SKRect _transitionBackdropDestination;
	private TransitionBackdropKey? _transitionBackdropSnapshotKey;
	private TransitionBackdropKey? _transitionBackdropPendingKey;
	private SKImage? _mediaComposite;
	private (SKImage Album, SKImage Artwork, int Generation, SKRect ArtworkBounds, float Radius)? _mediaCompositeKey;
	private bool _mediaCompositeApplied;
	private SKImage? _roundedMediaComposite;
	private (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? _roundedMediaCompositeKey;
	private (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? _roundedMediaPendingKey;
	private SKImage? _roundedAlbumSnapshot;
	private (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? _roundedAlbumSnapshotKey;
	private (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? _roundedAlbumSnapshotPendingKey;
	private (SKRect Bounds, SKRect Overlay, SKMatrix Matrix, int PaletteVersion,
		MediaBackdropTone Tone, bool Light, float CompactWeight)? _albumFieldSnapshotKey;
	private (SKRect Bounds, SKRect Overlay, SKMatrix Matrix, int PaletteVersion,
		MediaBackdropTone Tone, bool Light, float CompactWeight)? _albumFieldPendingKey;
	private SKPaint? _chromaTintPaint;
	private SKShader? _chromaTintShader;
	private (SKRect Bounds, int PaletteVersion, float Tint)? _chromaTintShaderKey;
	private SKPaint? _chromaTintCapturePaint;
	private SKBitmap? _chromaTintSnapshot;
	private SKRectI _chromaTintSnapshotBounds;
	private (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? _chromaTintSnapshotKey;
	private (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? _chromaTintPendingKey;
	private float[]? _chromaTintBgra;
	private (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? _chromaTintBgraKey;
	private readonly SKColorF[] _chromaTintColors = new SKColorF[5];
	private readonly SKColor[] _albumFieldBaseColors = new SKColor[5];
	private static readonly float[] AlbumFieldPositions = [0f, 0.24f, 0.5f, 0.76f, 1f];

	internal float RenderScale { get; set; } = 1f;
	internal bool BackdropPaletteInitialized => _backdropPaletteInitialized;
	internal float BackdropReveal => _backdropReveal;
	internal int BackdropPaletteVersion => _backdropPaletteVersion;
	internal bool MediaCompositeApplied
	{
		get => _mediaCompositeApplied;
		set => _mediaCompositeApplied = value;
	}
	internal float[]? ChromaTintBgra
	{
		get => _chromaTintBgra;
		set => _chromaTintBgra = value;
	}
	internal (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? ChromaTintBgraKey
	{
		get => _chromaTintBgraKey;
		set => _chromaTintBgraKey = value;
	}
	internal SKBitmap? ChromaTintSnapshot => _chromaTintSnapshot;
	internal SKRectI ChromaTintSnapshotBounds => _chromaTintSnapshotBounds;
	internal (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? ChromaTintSnapshotKey => _chromaTintSnapshotKey;

	private bool UpdateBackdropPalette(float deltaSeconds)
	{
		MediaPalette? source = _musicCardArtwork?.Palette;
		if (source is null)
		{
			_backdropPaletteInitialized = false;
			_backdropReveal = 0f;
			return false;
		}
		MediaBackdropTone tone = Theme.Chroma is not null
			? MediaBackdropTone.Chroma
			: (_lightSurface ? MediaBackdropTone.Light : MediaBackdropTone.Dark);
		if (!_cachedPaletteValid || _cachedPaletteTone != tone || _cachedPaletteSource != source)
		{
			_cachedPaletteTarget = MediaBackdropPalette.From(source.Value, tone);
			_cachedPaletteSource = source;
			_cachedPaletteTone = tone;
			_cachedPaletteValid = true;
		}
		MediaBackdropPalette target = _cachedPaletteTarget;
		if (!_backdropPaletteInitialized || ReduceMotion)
		{
			bool first = !_backdropPaletteInitialized;
			bool changed = first || _backdropPalette != target || _backdropTone != tone;
			_backdropPalette = target;
			if (changed)
			{
				_backdropPaletteVersion++;
			}
			_backdropTarget = target;
			_backdropTone = tone;
			_backdropPaletteInitialized = true;
			if (ReduceMotion)
			{
				_backdropReveal = 1f;
				return false;
			}
			if (first)
			{
				_backdropReveal = 0f;
			}
			return _backdropReveal < 0.999f;
		}
		if (tone != _backdropTone)
		{
			_backdropPalette = target;
			_backdropPaletteVersion++;
			_backdropTarget = target;
			_backdropTone = tone;
			return _backdropReveal < 0.999f;
		}
		_backdropTarget = target;
		_backdropReveal += (1f - _backdropReveal) * (1f - MathF.Exp(-deltaSeconds * 7f));
		if (_backdropReveal >= 0.995f)
		{
			_backdropReveal = 1f;
		}
		float amount = 1f - MathF.Exp(-deltaSeconds * 8.5f);
		MediaBackdropPalette next = MediaBackdropPalette.Lerp(_backdropPalette, _backdropTarget, amount);
		if (next != _backdropPalette)
		{
			_backdropPalette = next;
			_backdropPaletteVersion++;
		}
		bool moving = _backdropReveal < 1f;
		if (_backdropPalette.MaxDifference(_backdropTarget) <= 0.0015f)
		{
			if (_backdropPalette != _backdropTarget)
			{
				_backdropPalette = _backdropTarget;
				_backdropPaletteVersion++;
			}
		}
		else
		{
			moving = true;
		}
		return moving;
	}

	internal bool IsAlbumBackdropOpaque(in MediaPaintState panel, bool showMedia, bool showIdleFace)
	{
		if (Theme.Chroma is not null || _musicCardArtwork == null || !_backdropPaletteInitialized)
		{
			return false;
		}
		float expanded = showMedia ? panel.ExpandedOpacity : 0f;
		float compact = showIdleFace ? 0f : panel.CompactOpacity;
		float visibility = MathF.Max(expanded, compact);
		return visibility * _albumBackgroundAmount * _backdropReveal >= 1f;
	}

	internal void DrawAlbumBackdrop(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, bool showMedia,
		bool showIdleFace = false, bool chromaCpuTintApplied = false, bool settled = false)
	{
		_mediaCompositeApplied = false;
		if (_musicCardArtwork == null || !_backdropPaletteInitialized)
		{
			return;
		}
		float expanded = showMedia ? panel.ExpandedOpacity : 0f;
		float compact = showIdleFace ? 0f : panel.CompactOpacity;
		float visibility = MathF.Max(expanded, compact);
		if (visibility <= 0.001f)
		{
			return;
		}
		float opacity = visibility * _albumBackgroundAmount * _backdropReveal;
		if (opacity <= 0.003f)
		{
			return;
		}
		if (Theme.Chroma is not null)
		{
			DrawChromaAlbumTint(canvas, bounds, panel, MathF.Min(1f, (expanded + compact) * 8f) * _albumBackgroundAmount * _backdropReveal,
				chromaCpuTintApplied);
			return;
		}
		float flare = panel.NotchFlare;
		SKRect overlayBounds = IsSideDocked()
			? SKRect.Inflate(bounds, flare + 6f, flare + 2f)
			: new SKRect(bounds.Left - flare - 2f, bounds.Top - 6f, bounds.Right + flare + 2f, bounds.Bottom);
		float compactWeight = compact / (expanded + compact + 0.0001f);
		bool stable = opacity == 1f && _albumBackgroundAmount == 1f && _backdropReveal == 1f &&
			_backdropPalette == _backdropTarget;
		if (!settled && showMedia)
		{
			_albumFieldPendingKey = null;
			if (TryDrawTransitionBackdrop(canvas, bounds, overlayBounds, panel, opacity))
				return;
		}
		EnsureAlbumFieldShaders(bounds, showMedia ? ExpandedDrawPanel(panel) : panel);
		bool raster = canvas.Context == null;
		if (settled && stable && TryDrawAlbumFieldSnapshot(canvas, bounds, panel, overlayBounds, compactWeight))
		{
			return;
		}
		if (!settled || !stable)
		{
			_albumFieldPendingKey = null;
		}
		DrawAlbumBackdropCore(canvas, bounds, overlayBounds, opacity, compactWeight, raster);
	}

	private bool TryDrawTransitionBackdrop(SKCanvas canvas, SKRect bounds, SKRect overlayBounds,
		in MediaPaintState panel, float opacity)
	{
		if (Theme.Chroma is not null || IsSideDocked() || _albumBackgroundAmount < 0.999f ||
			_backdropReveal < 0.999f || _backdropPalette != _backdropTarget)
		{
			_transitionBackdropPendingKey = null;
			return false;
		}
		MediaPaintState expandedPanel = ExpandedDrawPanel(panel);
		SKRect artworkBounds = GetAlbumArtworkBounds(bounds, expandedPanel);
		float scale = MathF.Max(1f, RenderScale);
		var key = new TransitionBackdropKey(SnapshotRect(bounds), SnapshotRect(overlayBounds), SnapshotRect(artworkBounds), _backdropPaletteVersion,
			_backdropTone, _lightSurface, scale);
		if (_transitionBackdropSnapshot is not null && _transitionBackdropSnapshotKey == key)
		{
			DrawTransitionBackdropSnapshot(canvas, opacity);
			return true;
		}
		if (_transitionBackdropSnapshot is not null)
		{
			_transitionBackdropSnapshot.Dispose();
			_transitionBackdropSnapshot = null;
			_transitionBackdropSnapshotKey = null;
			_transitionBackdropDestination = default;
		}
		if (_transitionBackdropPendingKey != key)
		{
			_transitionBackdropPendingKey = key;
			return false;
		}
		int left = (int)MathF.Floor(overlayBounds.Left * scale);
		int top = (int)MathF.Floor(overlayBounds.Top * scale);
		int right = (int)MathF.Ceiling(overlayBounds.Right * scale);
		int bottom = (int)MathF.Ceiling(overlayBounds.Bottom * scale);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 4096 || height > 2048 || (long)width * height > 4_000_000)
		{
			_transitionBackdropPendingKey = null;
			return false;
		}
		EnsureAlbumFieldShaders(bounds, expandedPanel);
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
		if (surface == null)
		{
			_transitionBackdropPendingKey = null;
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Scale(scale);
		target.Translate(-left / scale, -top / scale);
		DrawAlbumBackdropCore(target, bounds, overlayBounds, 1f, 0f, rasterBottom: true);
		SKImage? image = surface.Snapshot();
		if (image == null)
		{
			_transitionBackdropPendingKey = null;
			return false;
		}
		_transitionBackdropSnapshot = image;
		_transitionBackdropDestination = new SKRect(left / scale, top / scale, right / scale, bottom / scale);
		_transitionBackdropSnapshotKey = key;
		_transitionBackdropPendingKey = null;
		DrawTransitionBackdropSnapshot(canvas, opacity);
		return true;
	}

	private void DrawTransitionBackdropSnapshot(SKCanvas canvas, float opacity)
	{
		byte alpha = (byte)Math.Clamp((int)MathF.Round(255f * opacity), 0, 255);
		canvas.DrawImage(_transitionBackdropSnapshot!, _transitionBackdropDestination, SnapshotDrawSampling(canvas),
			GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
	}

	// The expanded backdrop field is drawn from the final artwork geometry so the
	// gradients stay put while the artwork and panel springs are still settling.
	private MediaPaintState ExpandedDrawPanel(in MediaPaintState panel) => panel with
	{
		Mode = IslandMode.Expanded,
		CurrentPanel = CardPanel.Media,
		CompactOpacity = 0f,
		ExpandedOpacity = 1f,
		ArtworkAnchor = new SKPoint(_metrics.ExpandedArtInset, _metrics.ExpandedArtTop),
		ArtworkSize = _metrics.ExpandedArtSize,
		ArtworkRadius = _metrics.ExpandedArtRadius
	};

	private bool TryDrawAlbumFieldSnapshot(SKCanvas canvas, SKRect bounds, in MediaPaintState panel,
		SKRect overlayBounds, float compactWeight)
	{
		SKMatrix matrix = canvas.TotalMatrix;
		var key = (SnapshotRect(bounds), SnapshotRect(overlayBounds), matrix, _backdropPaletteVersion, _backdropTone, _lightSurface, compactWeight);
		if (_albumFieldSnapshot != null && _albumFieldSnapshotKey == key)
		{
			return DrawAlbumFieldSnapshotOrComposite(canvas, bounds, panel, matrix);
		}
		if (_albumFieldSnapshot != null)
		{
			DisposeAlbumFieldSnapshot();
		}
		// The animation's transition snapshot is drawn with the same core (opacity 1,
		// no compact weight), so a settled expanded frame can adopt its pixels instead
		// of rasterising the whole gradient field a second time.
		if (_albumFieldSnapshot == null && compactWeight == 0f && _transitionBackdropSnapshot != null &&
			_transitionBackdropSnapshotKey is { } transitionKey &&
			transitionKey.Bounds == SnapshotRect(bounds) && transitionKey.OverlayBounds == SnapshotRect(overlayBounds) &&
			transitionKey.PaletteVersion == _backdropPaletteVersion && transitionKey.Tone == _backdropTone &&
			transitionKey.Light == _lightSurface &&
			matrix.SkewX == 0f && matrix.SkewY == 0f && matrix.TransX == 0f && matrix.TransY == 0f &&
			MathF.Abs(matrix.ScaleX - transitionKey.Scale) < 0.001f && MathF.Abs(matrix.ScaleY - transitionKey.Scale) < 0.001f)
		{
			SKRect destination = _transitionBackdropDestination;
			int adoptLeft = (int)MathF.Round(destination.Left * transitionKey.Scale);
			int adoptTop = (int)MathF.Round(destination.Top * transitionKey.Scale);
			int adoptWidth = (int)MathF.Round(destination.Width * transitionKey.Scale);
			int adoptHeight = (int)MathF.Round(destination.Height * transitionKey.Scale);
			if (adoptWidth == _transitionBackdropSnapshot.Width && adoptHeight == _transitionBackdropSnapshot.Height)
			{
				_albumFieldSnapshot = _transitionBackdropSnapshot;
				_albumFieldSnapshotBounds = new SKRectI(adoptLeft, adoptTop, adoptLeft + adoptWidth, adoptTop + adoptHeight);
				_albumFieldSnapshotKey = key;
				_albumFieldPendingKey = null;
				_transitionBackdropSnapshot = null;
				_transitionBackdropSnapshotKey = null;
				_transitionBackdropDestination = default;
			}
		}
		if (_albumFieldSnapshot != null && _albumFieldSnapshotKey == key)
		{
			return DrawAlbumFieldSnapshotOrComposite(canvas, bounds, panel, matrix);
		}
		// Let changing geometry and palettes use the direct path; building a new
		// surface every animation frame costs more than the draws it replaces.
		if (_albumFieldPendingKey != key)
		{
			_albumFieldPendingKey = key;
			return false;
		}
		SKRect device = matrix.MapRect(overlayBounds);
		int left = (int)MathF.Floor(device.Left);
		int top = (int)MathF.Floor(device.Top);
		int right = (int)MathF.Ceiling(device.Right);
		int bottom = (int)MathF.Ceiling(device.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 8192 || height > 2048 || (long)width * height > 8_000_000)
		{
			_albumFieldPendingKey = null;
			return false;
		}
		SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
		using (SKSurface? surface = SKSurface.Create(info))
		{
			if (surface == null)
			{
				_albumFieldPendingKey = null;
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Black);
			target.Translate(-left, -top);
			target.Concat(matrix);
			DrawAlbumBackdropCore(target, bounds, overlayBounds, 1f, compactWeight, rasterBottom: true);
			_albumFieldSnapshot = surface.Snapshot();
			if (_albumFieldSnapshot == null)
			{
				_albumFieldPendingKey = null;
				return false;
			}
			_albumFieldSnapshotBounds = new SKRectI(left, top, right, bottom);
			_albumFieldSnapshotKey = key;
			_albumFieldPendingKey = null;
		}
		DrawAlbumFieldSnapshot(canvas);
		return true;
	}

	private bool DrawAlbumFieldSnapshotOrComposite(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, SKMatrix matrix)
	{
		if (TryDrawMediaComposite(canvas, bounds, panel, matrix))
		{
			_mediaCompositeApplied = true;
		}
		else
		{
			DrawAlbumFieldSnapshot(canvas);
		}
		return true;
	}

	private void DrawAlbumFieldSnapshot(SKCanvas canvas)
	{
		if (_albumFieldSnapshot == null)
		{
			return;
		}
		int saveCount = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_albumFieldSnapshot, _albumFieldSnapshotBounds.Left, _albumFieldSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(saveCount);
		}
	}

	private bool TryDrawMediaComposite(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, SKMatrix matrix)
	{
		if (_albumFieldSnapshot == null || _artworkSnapshot == null || !_artworkSnapshotKey.HasValue ||
			panel.Mode != IslandMode.Expanded || panel.CurrentPanel != CardPanel.Media ||
			panel.ExpandedOpacity < 0.999f || _playingAmount < 0.999f || IsTrackFlipActive() ||
			GetPausedArtworkDimming(panel) > 0.003f)
		{
			return false;
		}
		SKRect artworkBounds = GetAlbumArtworkBounds(bounds, panel);
		float radius = ScaleByPanelFactor(panel.ArtworkRadius);
		if (_artworkSnapshotKey != (artworkBounds, radius, matrix, _artworkGeneration))
		{
			return false;
		}
		var key = (_albumFieldSnapshot, _artworkSnapshot, _artworkGeneration, artworkBounds, radius);
		if (_mediaComposite == null || _mediaCompositeKey != key)
		{
			DisposeMediaComposite();
			SKRectI album = _albumFieldSnapshotBounds;
			using SKSurface? surface = SKSurface.Create(new SKImageInfo(album.Width, album.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Black);
			target.DrawImage(_albumFieldSnapshot, 0f, 0f, new SKSamplingOptions(SKFilterMode.Nearest));
			SKRectI artwork = _artworkSnapshotBounds;
			target.DrawImage(_artworkSnapshot, new SKRect(0f, 0f, artwork.Width, artwork.Height),
				new SKRect(artwork.Left - album.Left, artwork.Top - album.Top, artwork.Left - album.Left + artwork.Width, artwork.Top - album.Top + artwork.Height),
				new SKSamplingOptions(SKFilterMode.Nearest));
			_mediaComposite = surface.Snapshot();
			if (_mediaComposite == null)
			{
				return false;
			}
			_mediaCompositeKey = key;
		}
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_mediaComposite, _albumFieldSnapshotBounds.Left, _albumFieldSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	internal bool TryDrawRoundedMediaComposite(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, float cornerRadius)
	{
		if (_albumFieldSnapshot == null || _artworkSnapshot == null || !_artworkSnapshotKey.HasValue || _mediaComposite == null)
		{
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		SKRect artworkBounds = GetAlbumArtworkBounds(bounds, panel);
		float artworkRadius = ScaleByPanelFactor(panel.ArtworkRadius);
		if (_artworkSnapshotKey != (artworkBounds, artworkRadius, matrix, _artworkGeneration))
		{
			return false;
		}
		var sourceKey = (_albumFieldSnapshot, _artworkSnapshot, _artworkGeneration, artworkBounds, artworkRadius);
		if (_mediaCompositeKey != sourceKey)
		{
			return false;
		}
		return TryDrawRoundedSnapshot(canvas, _mediaComposite, bounds, cornerRadius, matrix,
			ref _roundedMediaComposite, ref _roundedMediaCompositeKey, ref _roundedMediaPendingKey);
	}

	internal bool TryDrawRoundedAlbumSnapshot(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, float cornerRadius)
	{
		if (Theme.Chroma is not null || _musicCardArtwork is null || !_backdropPaletteInitialized || _albumFieldSnapshot == null)
		{
			return false;
		}
		float compact = panel.CompactOpacity;
		float opacity = compact * _albumBackgroundAmount * _backdropReveal;
		if (opacity != 1f || _albumBackgroundAmount != 1f || _backdropReveal != 1f || _backdropPalette != _backdropTarget)
		{
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		float flare = panel.NotchFlare;
		SKRect overlayBounds = IsSideDocked()
			? SKRect.Inflate(bounds, flare + 6f, flare + 2f)
			: new SKRect(bounds.Left - flare - 2f, bounds.Top - 6f, bounds.Right + flare + 2f, bounds.Bottom);
		float compactWeight = compact / (compact + 0.0001f);
		var key = (SnapshotRect(bounds), SnapshotRect(overlayBounds), matrix, _backdropPaletteVersion, _backdropTone, _lightSurface, compactWeight);
		if (_albumFieldSnapshotKey != key)
		{
			return false;
		}
		return TryDrawRoundedSnapshot(canvas, _albumFieldSnapshot, bounds, cornerRadius, matrix,
			ref _roundedAlbumSnapshot, ref _roundedAlbumSnapshotKey, ref _roundedAlbumSnapshotPendingKey);
	}

	private bool TryDrawRoundedSnapshot(SKCanvas canvas, SKImage source, SKRect bounds, float cornerRadius, SKMatrix matrix,
		ref SKImage? rounded, ref (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? roundedKey,
		ref (SKImage Source, SKRect Bounds, float Radius, SKMatrix Matrix)? pendingKey)
	{
		var key = (source, bounds, cornerRadius, matrix);
		if (rounded == null || roundedKey != key)
		{
			rounded?.Dispose();
			rounded = null;
			roundedKey = null;
			if (pendingKey != key)
			{
				pendingKey = key;
				return false;
			}
			SKRectI sourceBounds = _albumFieldSnapshotBounds;
			using SKSurface? surface = SKSurface.Create(new SKImageInfo(sourceBounds.Width, sourceBounds.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
			if (surface == null)
			{
				pendingKey = null;
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-sourceBounds.Left, -sourceBounds.Top);
			target.Concat(matrix);
			ClipRoundRect(target, bounds, cornerRadius);
			target.ResetMatrix();
			target.DrawImage(source, 0f, 0f, new SKSamplingOptions(SKFilterMode.Nearest));
			rounded = surface.Snapshot();
			if (rounded == null)
			{
				pendingKey = null;
				return false;
			}
			roundedKey = key;
			pendingKey = null;
		}
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(rounded, _albumFieldSnapshotBounds.Left, _albumFieldSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private void DisposeMediaComposite()
	{
		_mediaComposite?.Dispose();
		_mediaComposite = null;
		_mediaCompositeKey = null;
		DisposeRoundedMediaComposite();
	}

	private void DisposeAlbumFieldSnapshot()
	{
		DisposeMediaComposite();
		DisposeRoundedAlbumSnapshot();
		_albumFieldSnapshot?.Dispose();
		_albumFieldSnapshot = null;
		_albumFieldSnapshotBounds = default;
		_albumFieldSnapshotKey = null;
		_albumFieldPendingKey = null;
	}

	private void DisposeRoundedMediaComposite()
	{
		_roundedMediaComposite?.Dispose();
		_roundedMediaComposite = null;
		_roundedMediaCompositeKey = null;
		_roundedMediaPendingKey = null;
	}

	private void DisposeRoundedAlbumSnapshot()
	{
		_roundedAlbumSnapshot?.Dispose();
		_roundedAlbumSnapshot = null;
		_roundedAlbumSnapshotKey = null;
		_roundedAlbumSnapshotPendingKey = null;
	}

	private void DrawAlbumBackdropCore(SKCanvas canvas, SKRect bounds,
		SKRect overlayBounds, float opacity, float compactWeight, bool rasterBottom)
	{
		canvas.Save();
		_whiteOverlayPaint.BlendMode = SKBlendMode.SrcOver;
		_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
		_whiteOverlayPaint.Shader = _albumFieldBaseShader;
		canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		if (_albumFieldKeyShader is not null)
		{
			_whiteOverlayPaint.Shader = _albumFieldKeyShader;
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		}
		if (_albumFieldCounterShader is not null)
		{
			_whiteOverlayPaint.Shader = _albumFieldCounterShader;
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		}
		_whiteOverlayPaint.Shader = null;
		if (_lightSurface)
		{
			_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(26f * opacity));
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		}
		else
		{
			EnsureAlbumGradients(bounds);
			_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
			_whiteOverlayPaint.Shader = _albumHorizontalGradient;
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
			_whiteOverlayPaint.Shader = _albumBottomGradient;
			// Skip the transparent part on raster. Changing the GPU quad also changes
			// interpolation rounding in the visible part during album fades.
			var bottom = overlayBounds;
			if (rasterBottom) bottom.Top = MathF.Max(bottom.Top, AlbumFadeTop(bounds));
			canvas.DrawRect(bottom, _whiteOverlayPaint);
			_whiteOverlayPaint.Shader = null;
			if (compactWeight > 0.003f)
			{
				_whiteOverlayPaint.Color = SKColors.Black.WithAlpha((byte)(44f * compactWeight * opacity));
				canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
			}
		}
		_whiteOverlayPaint.BlendMode = SKBlendMode.SrcOver;
		canvas.Restore();
	}

	internal void EnsureAlbumFieldShaders(SKRect bounds, in MediaPaintState panel)
	{
		SKRect cover = GetAlbumArtworkBounds(bounds, panel);
		if (_albumFieldBuilt && _albumFieldBounds == bounds && _albumFieldArtworkBounds == cover &&
			_albumFieldPaletteVersion == _backdropPaletteVersion)
		{
			return;
		}
		DisposeAlbumFieldShaders();
		MediaBackdropPalette palette = _backdropPalette;
		_albumFieldBaseColors[0] = ToBackdropColor(palette.Depth.Mix(palette.Primary, 0.16f));
		_albumFieldBaseColors[1] = ToBackdropColor(palette.Depth.Mix(palette.Primary, 0.62f));
		_albumFieldBaseColors[2] = ToBackdropColor(palette.Primary.Mix(palette.Secondary, 0.35f).Mix(palette.Depth, 0.22f));
		_albumFieldBaseColors[3] = ToBackdropColor(palette.Depth.Mix(palette.Secondary, 0.58f));
		_albumFieldBaseColors[4] = ToBackdropColor(palette.Depth.Mix(palette.Secondary, 0.14f));
		_albumFieldBaseShader = SKShader.CreateLinearGradient(
			new SKPoint(bounds.Left, bounds.Top),
			new SKPoint(bounds.Right, bounds.Bottom),
			_albumFieldBaseColors, AlbumFieldPositions, SKShaderTileMode.Clamp);

		if (_backdropTone != MediaBackdropTone.Chroma)
		{
			bool light = _backdropTone == MediaBackdropTone.Light;
			SKPoint keyCenter = cover.IsEmpty
				? new SKPoint(bounds.Left + bounds.Width * 0.18f, bounds.Top + bounds.Height * 0.42f)
				: new SKPoint(cover.MidX, cover.MidY);
			float keyRadius = MathF.Max(bounds.Width * 0.56f, cover.Width * 2.4f);
			SKColor keyCore = ToBackdropColor(palette.Primary.Mix(palette.Highlight, 0.34f), light ? (byte)88 : (byte)138);
			SKColor keyMiddle = ToBackdropColor(palette.Primary.Mix(palette.Highlight, 0.16f), light ? (byte)32 : (byte)50);
			SKColor keyEdge = ToBackdropColor(palette.Highlight, 0);
			_albumFieldKeyShader = SKShader.CreateRadialGradient(
				keyCenter, keyRadius, [keyCore, keyMiddle, keyEdge], [0f, 0.43f, 1f], SKShaderTileMode.Clamp);

			SKPoint counterCenter = new(
				bounds.Left + bounds.Width * 0.86f,
				bounds.Top + bounds.Height * 0.7f);
			float counterRadius = MathF.Max(bounds.Width * 0.44f, bounds.Height * 0.62f);
			SKColor counterCore = ToBackdropColor(palette.Secondary.Mix(palette.Highlight, 0.24f), light ? (byte)72 : (byte)104);
			SKColor counterMiddle = ToBackdropColor(palette.Secondary.Mix(palette.Highlight, 0.1f), light ? (byte)28 : (byte)44);
			SKColor counterEdge = ToBackdropColor(palette.Secondary, 0);
			_albumFieldCounterShader = SKShader.CreateRadialGradient(
				counterCenter, counterRadius, [counterCore, counterMiddle, counterEdge], [0f, 0.45f, 1f], SKShaderTileMode.Clamp);
		}

		_albumFieldBounds = bounds;
		_albumFieldArtworkBounds = cover;
		_albumFieldPaletteVersion = _backdropPaletteVersion;
		_albumFieldBuilt = true;
	}

	private void DisposeAlbumFieldShaders()
	{
		_albumFieldBaseShader?.Dispose();
		_albumFieldBaseShader = null;
		_albumFieldKeyShader?.Dispose();
		_albumFieldKeyShader = null;
		_albumFieldCounterShader?.Dispose();
		_albumFieldCounterShader = null;
		_albumFieldBuilt = false;
	}

	private static SKColor ToBackdropColor(OkLabColor color, byte alpha = 255)
	{
		RgbColor rgb = color.ToRgb();
		return new SKColor(rgb.R, rgb.G, rgb.B, alpha);
	}

	private void DrawChromaAlbumTint(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, float opacity, bool chromaCpuTintApplied)
	{
		if (chromaCpuTintApplied)
		{
			return;
		}
		if (opacity <= 0.003f || !_backdropPaletteInitialized)
		{
			return;
		}
		EnsureAlbumFieldShaders(bounds, panel);
		// White is neutral for Modulate. Keep alpha opaque so the tint preserves the panel's opacity.
		float tint = (_lightSurface ? 0.34f : 0.62f) * opacity;
		var destination = SKRect.Inflate(bounds, bounds.Width * 0.12f + 40f, 40f);
		EnsureChromaTintShader(bounds, tint);
		_chromaTintPaint ??= new SKPaint { BlendMode = SKBlendMode.Modulate };
		if (canvas.Context == null && opacity >= 0.999f)
		{
			SKMatrix matrix = canvas.TotalMatrix;
			var snapshotKey = (bounds, _backdropPaletteVersion, tint, matrix);
			if (_chromaTintSnapshot is not null && _chromaTintSnapshotKey == snapshotKey)
			{
				DrawChromaTintSnapshot(canvas);
				return;
			}
			DisposeChromaTintSnapshot(clearPending: false);
			if (_chromaTintPendingKey != snapshotKey)
			{
				_chromaTintPendingKey = snapshotKey;
			}
			else if (BuildChromaTintSnapshot(canvas, bounds, panel, matrix, destination, snapshotKey))
			{
				DrawChromaTintSnapshot(canvas);
				return;
			}
		}
		else
		{
			_chromaTintPendingKey = null;
		}
		_chromaTintPaint.Shader = _chromaTintShader;
		canvas.DrawRect(destination, _chromaTintPaint);
		_chromaTintPaint.Shader = null;
	}

	internal void EnsureChromaTintShader(SKRect bounds, float tint)
	{
		float white = 1f - tint;
		var shaderKey = (bounds, _backdropPaletteVersion, tint);
		if (_chromaTintShader is not null && _chromaTintShaderKey == shaderKey)
		{
			return;
		}
		_chromaTintShader?.Dispose();
		for (int index = 0; index < _chromaTintColors.Length; index++)
		{
			SKColor color = _albumFieldBaseColors[index];
			_chromaTintColors[index] = new SKColorF(
				tint * (color.Red / 255f) + white,
				tint * (color.Green / 255f) + white,
				tint * (color.Blue / 255f) + white, 1f);
		}
		_chromaTintShader = SKShader.CreateLinearGradient(
			new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Right, bounds.Bottom),
			_chromaTintColors, null, AlbumFieldPositions, SKShaderTileMode.Clamp);
		_chromaTintShaderKey = shaderKey;
	}

	private bool BuildChromaTintSnapshot(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, SKMatrix matrix,
		SKRect destination, (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix) snapshotKey)
	{
		float padding = 4f + panel.NotchFlare;
		SKRect device = matrix.MapRect(SKRect.Inflate(bounds, padding, padding));
		int left = (int)MathF.Floor(device.Left);
		int top = (int)MathF.Floor(device.Top);
		int right = (int)MathF.Ceiling(device.Right);
		int bottom = (int)MathF.Ceiling(device.Bottom);
		int width = right - left;
		int height = bottom - top;
		// The F32 snapshot costs 16 bytes per pixel; cap the transient allocation near 16 MB.
		if (width <= 0 || height <= 0 || width > 4096 || height > 2048 || (long)width * height > 1_000_000)
		{
			_chromaTintPendingKey = null;
			return false;
		}
		SKBitmap bitmap = new(new SKImageInfo(width, height, SKColorType.RgbaF32, SKAlphaType.Premul));
		using (SKCanvas target = new(bitmap))
		{
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Concat(matrix);
			_chromaTintCapturePaint ??= new SKPaint();
			_chromaTintCapturePaint.Shader = _chromaTintShader;
			target.DrawRect(destination, _chromaTintCapturePaint);
			_chromaTintCapturePaint.Shader = null;
		}
		_chromaTintSnapshot = bitmap;
		_chromaTintSnapshotBounds = new SKRectI(left, top, right, bottom);
		_chromaTintSnapshotKey = snapshotKey;
		_chromaTintPendingKey = null;
		return true;
	}

	private void DrawChromaTintSnapshot(SKCanvas canvas)
	{
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawBitmap(_chromaTintSnapshot!, _chromaTintSnapshotBounds.Left, _chromaTintSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest), _chromaTintPaint);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
	}

	private void DisposeChromaTintSnapshot(bool clearPending = true)
	{
		_chromaTintSnapshot?.Dispose();
		_chromaTintSnapshot = null;
		_chromaTintSnapshotKey = null;
		_chromaTintBgra = null;
		_chromaTintBgraKey = null;
		if (clearPending)
			_chromaTintPendingKey = null;
	}

	private static float AlbumFadeTop(SKRect bounds) => bounds.Bottom - bounds.Height * 0.45f;

	private static float SnapshotCoordinate(float value) => MathF.Round(value * 64f) / 64f;

	private static SKRect SnapshotRect(SKRect bounds) =>
		new(SnapshotCoordinate(bounds.Left), SnapshotCoordinate(bounds.Top),
			SnapshotCoordinate(bounds.Right), SnapshotCoordinate(bounds.Bottom));

	private void EnsureAlbumGradients(SKRect bounds)
	{
		if (_albumHorizontalGradient is not null && _albumBottomGradient is not null && _albumGradientBounds == bounds)
		{
			return;
		}

		_albumHorizontalGradient?.Dispose();
		_albumBottomGradient?.Dispose();
		_albumHorizontalGradient = SKShader.CreateLinearGradient(
			new SKPoint(bounds.Left, 0f), new SKPoint(bounds.Right, 0f),
			[new SKColor(0, 0, 0, 14), new SKColor(0, 0, 0, 46), new SKColor(0, 0, 0, 84)],
			[0f, 0.36f, 1f], SKShaderTileMode.Clamp);
		_albumBottomGradient = SKShader.CreateLinearGradient(
			new SKPoint(0f, bounds.Bottom), new SKPoint(0f, AlbumFadeTop(bounds)),
			[new SKColor(0, 0, 0, 92), new SKColor(0, 0, 0, 0)], SKShaderTileMode.Clamp);
		_albumGradientBounds = bounds;
	}

	private void DisposeBackdropResources()
	{
		_whiteOverlayPaint.Dispose();
		DisposeMediaComposite();
		DisposeRoundedAlbumSnapshot();
		_albumFieldSnapshot?.Dispose();
		_albumFieldSnapshot = null;
		_albumFieldSnapshotBounds = default;
		_albumFieldSnapshotKey = null;
		_albumFieldPendingKey = null;
		_transitionBackdropSnapshot?.Dispose();
		_transitionBackdropSnapshot = null;
		_transitionBackdropSnapshotKey = null;
		_transitionBackdropPendingKey = null;
		_transitionBackdropDestination = default;
		_albumHorizontalGradient?.Dispose();
		_albumBottomGradient?.Dispose();
		DisposeAlbumFieldShaders();
		_chromaTintPaint?.Dispose();
		_chromaTintShader?.Dispose();
		_chromaTintShader = null;
		_chromaTintShaderKey = null;
		_chromaTintCapturePaint?.Dispose();
		DisposeChromaTintSnapshot();
	}
}
