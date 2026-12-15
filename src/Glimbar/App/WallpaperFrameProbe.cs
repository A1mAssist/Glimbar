using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace Glimbar.App;

internal static class WallpaperFrameProbe
{
	private static readonly string? OutputDirectory = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_PROBE");
	private static readonly HashSet<long> FramesToSave = ParseFrameNumbers(Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_PROBE_SAVE"));
	private static readonly object Sync = new();
	private static StreamWriter? _writer;
	private static ID3D11Texture2D? _staging;
	private static (nint Device, uint Width, uint Height, Format Format) _stagingKey;
	public static long FrameCount { get; private set; }

	internal static HashSet<long> ParseFrameNumbers(string? selection)
	{
		HashSet<long> result = [];
		if (string.IsNullOrEmpty(selection)) return result;
		foreach (string part in selection.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			if (long.TryParse(part, CultureInfo.InvariantCulture, out long frame) && frame >= 0) result.Add(frame);
		return result;
	}

	public static void WriteComment(string message)
	{
		if (string.IsNullOrEmpty(OutputDirectory)) return;
		lock (Sync) GetWriter(OutputDirectory).WriteLine("# " + message);
	}

	public static void CaptureFrame(ID3D11Device device, ID3D11Texture2D texture, long timestamp)
	{
		if (string.IsNullOrEmpty(OutputDirectory)) return;
		lock (Sync)
		{
			var writer = GetWriter(OutputDirectory);
			var description = texture.Description;
			var staging = GetStagingTexture(device, description, writer);
			var context = device.ImmediateContext;
			context.CopyResource(staging, texture);
			var mapped = context.Map(staging, 0u);
			try { WriteFrame(OutputDirectory, writer, FrameCount++, timestamp, description, mapped); }
			finally { context.Unmap(staging, 0u); }
		}
	}

	private static ID3D11Texture2D GetStagingTexture(ID3D11Device device, Texture2DDescription source, StreamWriter writer)
	{
		var key = (device.NativePointer, source.Width, source.Height, source.Format);
		if (_staging != null && key == _stagingKey) return _staging;
		var replacement = device.CreateTexture2D(new Texture2DDescription
		{
			Width = source.Width,
			Height = source.Height,
			MipLevels = 1,
			ArraySize = 1,
			Format = source.Format,
			SampleDescription = new SampleDescription(1, 0),
			Usage = ResourceUsage.Staging,
			CPUAccessFlags = CpuAccessFlags.Read
		});
		_staging?.Dispose();
		_staging = replacement;
		_stagingKey = key;
		writer.WriteLine($"# frames are {source.Width}x{source.Height} {source.Format}");
		return replacement;
	}

	private static unsafe void WriteFrame(string directory, StreamWriter writer, long number, long timestamp,
		Texture2DDescription source, MappedSubresource mapped)
	{
		bool nv12 = source.Format == Format.NV12;
		int rows = nv12 ? (int)source.Height * 3 / 2 : (int)source.Height;
		int rowBytes = nv12 ? (int)source.Width : (int)source.Width * 4;
		using FileStream? output = FramesToSave.Contains(number)
			? File.Create(Path.Combine(directory, $"frame-{number}.{(nv12 ? "nv12" : "bgra")}")) : null;
		// The existing probe CSV identifies decoded frames by the visible bytes, excluding GPU row padding.
		using var digest = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
		for (int row = 0; row < rows; row++)
		{
			ReadOnlySpan<byte> bytes = new((void*)(mapped.DataPointer + (nint)(row * mapped.RowPitch)), rowBytes);
			digest.AppendData(bytes);
			output?.Write(bytes);
		}
		writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{number},{timestamp},{Convert.ToHexString(digest.GetHashAndReset())}"));
	}

	private static StreamWriter GetWriter(string directory)
	{
		if (_writer != null) return _writer;
		Directory.CreateDirectory(directory);
		return _writer = new StreamWriter(Path.Combine(directory, "frames.csv")) { AutoFlush = true };
	}
}
