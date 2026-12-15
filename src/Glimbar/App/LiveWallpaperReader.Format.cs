using System;
using System.Buffers.Binary;
using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;
using Glimbar.Shell.Taskbar;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.MediaFoundation;

namespace Glimbar.App;

internal sealed partial class LiveWallpaperReader
{
	private static readonly Guid FrameSizeKey = new("1652c33d-d6b2-4012-b834-72030849a37d");
	private static readonly Guid FrameRateKey = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
	private static readonly Guid TransferFunctionKey = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
	private static readonly Guid VideoPrimariesKey = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
	private static readonly Guid[] ApertureKeys = [MediaTypeAttributeKeys.MinimumDisplayAperture, MediaTypeAttributeKeys.GeometricAperture];
	private readonly record struct VideoGeometry(int Width, int Height, RawRect Source, double Fps, int Rotation, int DisplayWidth, int DisplayHeight);

	private VideoGeometry ReadGeometry(IMFMediaType output, IMFMediaType input)
	{
		ulong size = output.GetUInt64(FrameSizeKey);
		int width = (int)(size >> 32), height = (int)(uint)size;
		ulong rate = output.GetUInt64(FrameRateKey);
		uint numerator = (uint)(rate >> 32), denominator = (uint)rate;
		double fps = numerator == 0 || denominator == 0 ? 30 : (double)numerator / denominator;
		var crop = ReadAperture(output, width, height) ?? ReadAperture(input, width, height) ?? ReadFrameBounds(input, width, height);
		var (across, down) = ReadPixelAspect(output);
		if (across == down) (across, down) = ReadPixelAspect(input);
		var display = ScreenVideoGeometry.FitPixelAspect(crop.Right - crop.Left, crop.Bottom - crop.Top, across, down);
		int rotation = RotationGeometry.NormalizeRotationDegrees(ReadRotation(output) ?? ReadRotation(input) ?? 0);
		if (rotation != 0 && !D3D11VideoProcessor.SupportsRotation(_device, width, height, FrameRate(fps)))
		{
			AppLogger.Log($"Live wallpaper: video processor cannot rotate by {rotation} degrees. Showing the stored orientation");
			rotation = 0;
		}
		var rotated = RotationGeometry.GetRotatedSize(display.Width, display.Height, rotation);
		return new(width, height, crop, fps, rotation, rotated.Width, rotated.Height);
	}

	private static RawRect ReadFrameBounds(IMFMediaType input, int width, int height)
	{
		ulong size;
		try { size = input.GetUInt64(FrameSizeKey); }
		catch (SharpGenException) { return new(0, 0, width, height); }
		int sourceWidth = (int)(size >> 32), sourceHeight = (int)(uint)size;
		return sourceWidth > 0 && sourceWidth <= width && sourceHeight > 0 && sourceHeight <= height
			? new(0, 0, sourceWidth, sourceHeight) : new(0, 0, width, height);
	}

	private static RawRect? ReadAperture(IMFMediaType type, int width, int height)
	{
		foreach (var key in ApertureKeys)
		{
			byte[] data;
			try { data = type.GetBlob(key); }
			catch (SharpGenException) { continue; }
			if (WallpaperAperture.Parse(data, width, height) is { } rect)
				return new RawRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
		}
		return null;
	}

	private static (uint Across, uint Down) ReadPixelAspect(IMFMediaType type)
	{
		try
		{
			ulong aspect = type.GetUInt64(MediaTypeAttributeKeys.PixelAspectRatio);
			return ((uint)(aspect >> 32), (uint)aspect);
		}
		catch (SharpGenException) { return (1, 1); }
	}

	private static int? ReadRotation(IMFMediaType type)
	{
		try { return (int)type.GetUInt32(MediaTypeAttributeKeys.VideoRotation); }
		catch (SharpGenException) { return null; }
	}

	private static VideoLight ReadVideoLight(params ReadOnlySpan<IMFMediaType> types)
	{
		int? transfer = null, primaries = null;
		foreach (var type in types)
		{
			transfer ??= ReadColourAttribute(type, TransferFunctionKey);
			primaries ??= ReadColourAttribute(type, VideoPrimariesKey);
		}
		return VideoLightResolver.ResolveFromFormat(transfer, primaries);
	}

	private static int? ReadColourAttribute(IMFMediaType type, Guid key)
	{
		try
		{
			uint value = type.GetUInt32(key);
			return value == 0 ? null : (int)value;
		}
		catch (SharpGenException) { return null; }
	}

	private static Rational FrameRate(double fps) => new((uint)Math.Round(fps * 1000), 1000);

	private bool CanConvert(IMFMediaType type, VideoLight light) =>
		SupportsProcessorConversion(type, light) || (light != VideoLight.Screen && D3D11VideoFrameConverter.IsSupported(_device));

	private bool SupportsProcessorConversion(IMFMediaType type, VideoLight light)
	{
		if (PreferShaderHdr && light != VideoLight.Screen) return false;
		ulong size = type.GetUInt64(FrameSizeKey);
		return D3D11VideoProcessor.SupportsP010(_device, (int)(size >> 32), (int)(uint)size, light, _useNv12);
	}

	private D3D11VideoProcessor CreateProcessor(int width, int height) => new(_device, width, height,
		_outputSize.Width, _outputSize.Height, FrameRate(FramesPerSecond), true, FrameHeight >= 720, _useNv12,
		RotationGeometry.NormalizeRotationForVideoProcessor(RotationDegrees));

	private void ResetVideoProcessor()
	{
		if (_hdrConverter != null)
		{
			var processor = CreateProcessor(FrameWidth, FrameHeight);
			_hdrConverter.Dispose();
			_hdrConverter = null;
			_processor.Dispose();
			_processor = processor;
			_appliedColour = WallpaperColour.Default;
		}
		else _processor.SetVideoLight(VideoLight.Screen);
		SourceVideoLight = VideoLight.Screen;
	}

	private void ConfigureVideoLight(VideoLight light, IMFMediaType type)
	{
		if (light == VideoLight.Screen || SupportsProcessorConversion(type, light))
		{
			if (_hdrConverter != null) ResetVideoProcessor();
			_processor.SetVideoLight(light);
		}
		else
		{
			var (width, height) = RotationGeometry.GetRotatedSize(_outputSize.Width, _outputSize.Height, RotationDegrees);
			// NV12 chroma covers a 2x2 block, so the intermediate surface must be even.
			width += width & 1;
			height += height & 1;
			var converter = new D3D11VideoFrameConverter(_device, SourceRect, width, height, light, FrameRate(FramesPerSecond), FrameHeight >= 720);
			D3D11VideoProcessor processor;
			try { processor = CreateProcessor(width, height); }
			catch { converter.Dispose(); throw; }
			_hdrConverter?.Dispose();
			_hdrConverter = converter;
			_processor.Dispose();
			_processor = processor;
			_appliedColour = WallpaperColour.Default;
		}
		SourceVideoLight = light;
	}

	private bool UpdateFormat(LiveWallpaperDecoder decoder)
	{
		decoder.OutputFormatChanged = false;
		if (!decoder.IsP010)
		{
			if (_hdrConverter != null || SourceVideoLight != VideoLight.Screen) ResetVideoProcessor();
			return true;
		}
		var light = ReadVideoLight(decoder.OutputMediaType, decoder.InputMediaType);
		if (light != SourceVideoLight)
		{
			if (!CanConvert(decoder.OutputMediaType, light)) return false;
			try { ConfigureVideoLight(light, decoder.OutputMediaType); }
			catch (SharpGenException error)
			{
				AppLogger.Log($"Live wallpaper: cannot convert {light} frames ({error.Message})");
				return false;
			}
		}
		else if (_startedInP010) return true;
		AppLogger.Log($"Live wallpaper: 10-bit {light} frames, shader conversion {(_hdrConverter != null ? "on" : "off")}");
		return true;
	}

	public void SetWallpaperColour(WallpaperColour colour)
	{
		lock (_colourLock) _requestedColour = colour;
	}

	private void ApplyRequestedColour()
	{
		WallpaperColour colour;
		lock (_colourLock) colour = _requestedColour;
		if (colour == _appliedColour) return;
		if (!_loggedControls)
		{
			_loggedControls = true;
			AppLogger.Log("Live wallpaper: colour controls " + _processor.DescribeColourControls());
		}
		string? note = _processor.ApplyColour(colour);
		_appliedColour = colour;
		AppLogger.Log($"Live wallpaper: colours hue {colour.Hue}, saturation {colour.Saturation}%, brightness {colour.Brightness}, contrast {colour.Contrast}%" +
			(note == null ? "" : $" ({note})"));
	}
}

internal static class WallpaperAperture
{
	// MFVideoArea stores each offset as a fractional WORD followed by a signed pixel offset.
	public static (int Left, int Top, int Right, int Bottom)? Parse(ReadOnlySpan<byte> data, int width, int height)
	{
		if (data.Length < 16) return null;
		int x = BinaryPrimitives.ReadInt16LittleEndian(data[2..]);
		int y = BinaryPrimitives.ReadInt16LittleEndian(data[6..]);
		int w = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
		int h = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
		if (x < 0 || y < 0 || w <= 0 || h <= 0 || w > width || h > height || x > width - w || y > height - h) return null;
		return (x, y, x + w, y + h);
	}
}
