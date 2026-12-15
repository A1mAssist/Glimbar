using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class WpfStallResolver
{
	public const int WatchdogDelayMilliseconds = 3000;

	public const int MaximumResolveAttempts = 4;

	private const int _maxFrames = 18;

	private const long _stallThresholdMs = 20000L;

	public static bool ShouldResolve(int attempt, long elapsedMs)
	{
		if (attempt < 4)
		{
			if (attempt != 0)
			{
				return elapsedMs >= 20000;
			}
			return true;
		}
		return false;
	}

	public static string FormatRecentFrames(string title, IReadOnlyList<string> frames)
	{
		List<string> list = new List<string>(18);
		foreach (string item in frames)
		{
			if (list.Count == 18)
			{
				list.Add("...");
				break;
			}
			if (list.Count > 0)
			{
				if (list[list.Count - 1] == item)
				{
					continue;
				}
			}
			list.Add(item);
		}
		return "Stall: " + title + ": " + ((list.Count == 0) ? "could not be read" : string.Join(" < ", list));
	}

	public static string FormatFunction(string module, string? function, ulong offset)
	{
		if (module.Length != 0)
		{
			if (function == null || function.Length <= 0)
			{
				return $"{module}+0x{offset:X}";
			}
			return module + "!" + function;
		}
		return "(no program)";
	}

	public static string? DetectStallKind(IReadOnlyList<string> frames)
	{
		if (!frames.Any((string text) => text.StartsWith("wpfgfx", StringComparison.OrdinalIgnoreCase)))
		{
			if (!frames.Any((string text) => text.StartsWith("penimc", StringComparison.OrdinalIgnoreCase)))
			{
				return null;
			}
			return "pen and touch";
		}
		return "drawing";
	}
}
