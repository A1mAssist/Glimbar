using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarIconSpecReader
{
	public enum Form
	{
		Tile,
		Unplated,
		LightUnplated
	}

	public record struct TaskbarIconSpecReaderValue(string Name, Form Form, int Pixels, bool Padded);

	private const int _minIconSize = 12;

	private const byte _opaqueAlphaThreshold = 250;

	private const double _opaqueBorderRatio = 0.99;

	private const int _colourTolerance = 40;

	private const int _nearWhiteChannelThreshold = 225;

	private const double _nearWhitePixelRatio = 0.95;

	private const byte _visibleAlphaThreshold = 32;

	private const int _defaultIconSize = 44;

	private const int _maxExplicitIconSize = 1024;

	public static bool HasOpaqueBorder(ReadOnlySpan<byte> pixels, int width, int height)
	{
		if (!HasValidPixelBuffer(pixels, width, height))
		{
			return false;
		}
		int opaqueCount = 0;
		int borderCount = 0;
		foreach (int offset in EnumerateBorderOffsets(width, height))
		{
			borderCount++;
			if (pixels[offset + 3] >= _opaqueAlphaThreshold)
			{
				opaqueCount++;
			}
		}
		return (double)opaqueCount >= (double)borderCount * _opaqueBorderRatio;
	}

	public static (byte R, byte G, byte B) GetAverageBorderColor(ReadOnlySpan<byte> pixels, int width, int height)
	{
		if (!HasValidPixelBuffer(pixels, width, height))
		{
			return default;
		}
		long red = 0L;
		long green = 0L;
		long blue = 0L;
		long count = 0L;
		foreach (int offset in EnumerateBorderOffsets(width, height))
		{
			blue += pixels[offset];
			green += pixels[offset + 1];
			red += pixels[offset + 2];
			count++;
		}
		return (R: (byte)(red / count), G: (byte)(green / count), B: (byte)(blue / count));
	}

	public static bool IsCloseToColorRef((byte R, byte G, byte B) colour, uint colorRef)
	{
		if (Math.Abs((int)(colour.R - (colorRef & 0xFF))) <= _colourTolerance && Math.Abs((int)(colour.G - ((colorRef >> 8) & 0xFF))) <= _colourTolerance)
		{
			return Math.Abs((int)(colour.B - ((colorRef >> 16) & 0xFF))) <= _colourTolerance;
		}
		return false;
	}

	public static bool IsMostlyWhite(ReadOnlySpan<byte> pixels, int width, int height)
	{
		if (pixels.Length < width * height * 4)
		{
			return true;
		}
		int whiteCount = 0;
		int visibleCount = 0;
		for (int index = 0; index + 3 < width * height * 4; index += 4)
		{
			if (pixels[index + 3] >= _visibleAlphaThreshold)
			{
				visibleCount++;
				if (Math.Min(pixels[index], Math.Min(pixels[index + 1], pixels[index + 2])) >= _nearWhiteChannelThreshold)
				{
					whiteCount++;
				}
			}
		}
		return (double)whiteCount >= (double)visibleCount * _nearWhitePixelRatio;
	}

	public static (string Name, bool Unplated)? SelectIconAsset(IEnumerable<string> fileNames, string assetName, int preferredSize, bool lightTheme)
	{
		int extensionIndex = assetName.LastIndexOf('.');
		if (extensionIndex <= 0)
		{
			return null;
		}
		string stem = assetName.Substring(0, extensionIndex);
		string extension = assetName.Substring(extensionIndex);
		var candidates = fileNames.Select(name => ParseSpec(name, stem, extension)).OfType<TaskbarIconSpecReaderValue>().ToList();
		Form[] preferredForms = lightTheme
			? [Form.LightUnplated, Form.Unplated, Form.Tile]
			: [Form.Unplated, Form.LightUnplated, Form.Tile];
		foreach (Form form in preferredForms)
		{
			TaskbarIconSpecReaderValue? selected = SelectPreferred(candidates.Where((TaskbarIconSpecReaderValue spec) => spec.Form == form), preferredSize);
			if (selected.HasValue)
			{
				return (selected.GetValueOrDefault().Name, form != Form.Tile);
			}
		}
		return null;
	}

	private static TaskbarIconSpecReaderValue? SelectPreferred(IEnumerable<TaskbarIconSpecReaderValue> candidates, int preferredSize)
	{
		TaskbarIconSpecReaderValue? result = null;
		foreach (TaskbarIconSpecReaderValue item in candidates)
		{
			if (result.HasValue)
			{
				TaskbarIconSpecReaderValue valueOrDefault = result.GetValueOrDefault();
				if (!IsPreferredOver(item, valueOrDefault, preferredSize))
				{
					continue;
				}
			}
			result = item;
		}
		return result;
	}

	private static bool IsPreferredOver(TaskbarIconSpecReaderValue candidate, TaskbarIconSpecReaderValue current, int preferredSize)
	{
		bool candidateFits = candidate.Pixels >= preferredSize;
		bool currentFits = current.Pixels >= preferredSize;
		if (candidateFits != currentFits)
		{
			return candidateFits;
		}
		if (candidate.Pixels != current.Pixels)
		{
			if (!candidateFits)
			{
				return candidate.Pixels > current.Pixels;
			}
			return candidate.Pixels < current.Pixels;
		}
		if (current.Padded)
		{
			return !candidate.Padded;
		}
		return false;
	}

	private static TaskbarIconSpecReaderValue? ParseSpec(string fileName, string stem, string extension)
	{
		if (fileName.Length < stem.Length + extension.Length)
		{
			return null;
		}
		if (!fileName.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string suffix = fileName.Substring(stem.Length, fileName.Length - extension.Length - stem.Length);
		if (suffix.Length == 0)
		{
			return new TaskbarIconSpecReaderValue(fileName, Form.Tile, _defaultIconSize, true);
		}
		if (suffix[0] != '.')
		{
			return null;
		}
		Form form = Form.Tile;
		int pixels = _defaultIconSize;
		bool padded = true;
		foreach (string qualifier in suffix.Substring(1).Split('_', '.'))
		{
			int separator = qualifier.IndexOf('-');
			string key = separator >= 0 ? qualifier.Substring(0, separator) : qualifier;
			string value = separator >= 0 ? qualifier.Substring(separator + 1) : "";
			switch (key.ToLowerInvariant())
			{
				case "targetsize" when int.TryParse(value, out int size) && size > 0 && size <= _maxExplicitIconSize:
					padded = false;
					pixels = size;
					break;
				case "scale" when int.TryParse(value, out int scale) && scale > 0 && scale <= 1000:
					pixels = _defaultIconSize * scale / 100;
					break;
				case "altform" when value.Equals("unplated", StringComparison.OrdinalIgnoreCase):
					form = Form.Unplated;
					break;
				case "altform" when value.Equals("lightunplated", StringComparison.OrdinalIgnoreCase):
					form = Form.LightUnplated;
					break;
				case "theme" when value.Equals("dark", StringComparison.OrdinalIgnoreCase):
				case "contrast" when value.Equals("standard", StringComparison.OrdinalIgnoreCase):
					break;
				default:
					return null;
			}
		}
		return new TaskbarIconSpecReaderValue(fileName, form, pixels, padded);
	}

	private static bool HasValidPixelBuffer(ReadOnlySpan<byte> pixels, int width, int height)
	{
		if (width >= _minIconSize && height >= _minIconSize)
		{
			return pixels.Length >= width * height * 4;
		}
		return false;
	}

	private static IEnumerable<int> EnumerateBorderOffsets(int width, int height)
	{
		for (int index = width / 4; index < width - width / 4; index++)
		{
			yield return (width + index) * 4;
			yield return ((height - 2) * width + index) * 4;
		}
		for (int index = height / 4; index < height - height / 4; index++)
		{
			yield return (index * width + 1) * 4;
			yield return (index * width + width - 2) * 4;
		}
	}
}
