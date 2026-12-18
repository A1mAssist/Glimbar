using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class GpuInstanceParser
{
	public const double PreferredAdapterTolerancePercent = 10.0;

	[ThreadStatic]
	private static Dictionary<(long Luid, int Physical, int Engine), double>? _loadByEngine;

	[ThreadStatic]
	private static Dictionary<long, double>? _focusPeakByAdapter;

	[ThreadStatic]
	private static Dictionary<long, double>? _peakByAdapter;

	public static GpuEngineInstance? TryParseInstance(string instanceName)
	{
		string[] parts = instanceName.Split('_', 11);
		if (parts.Length < 10 || parts[0] != "pid" || parts[2] != "luid" || parts[5] != "phys" || parts[7] != "eng")
		{
			return null;
		}
		if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var processId))
		{
			return null;
		}
		if (!TryParseHexId(parts[3], out var luidHigh) || !TryParseHexId(parts[4], out var luidLow))
		{
			return null;
		}
		if (!int.TryParse(parts[6], NumberStyles.None, CultureInfo.InvariantCulture, out var physicalIndex))
		{
			return null;
		}
		if (!int.TryParse(parts[8], NumberStyles.None, CultureInfo.InvariantCulture, out var engineIndex))
		{
			return null;
		}
		if (parts[9] != "engtype")
		{
			return null;
		}
		string engineType = parts.Length > 10 ? parts[10] : "";
		return new GpuEngineInstance(processId, (long)((luidHigh << 32) | luidLow), physicalIndex, engineIndex, engineType);
	}

	private static bool TryParseHexId(string text, out ulong value)
	{
		value = 0uL;
		if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
		{
			return value <= uint.MaxValue;
		}
		return false;
	}

	public static IReadOnlyList<GpuAdapterLoad> AggregateSamples(IEnumerable<(string Instance, double Percent)> samples, IReadOnlyCollection<int>? focus = null)
	{
		return AggregateResolvedSamples(samples.Select(((string Instance, double Percent) sample) => (TryParseInstance(sample.Instance), Percent: sample.Percent)), focus);
	}

	public static IReadOnlyList<GpuAdapterLoad> AggregateResolvedSamples(IEnumerable<(GpuEngineInstance? Instance, double Percent)> samples, IReadOnlyCollection<int>? focus = null)
	{
		Dictionary<(long Luid, int Physical, int Engine), double> loadByEngine = _loadByEngine ??= new();
		Dictionary<long, double> focusPeakByAdapter = _focusPeakByAdapter ??= new();
		loadByEngine.Clear();
		focusPeakByAdapter.Clear();
		foreach (var (instance, percent) in samples)
		{
			if (instance is not { } engine || !double.IsFinite(percent))
			{
				continue;
			}
			var key = (engine.Luid, engine.Physical, engine.Engine);
			loadByEngine[key] = loadByEngine.GetValueOrDefault(key) + Math.Max(0.0, percent);
			if (percent > 0.0 && focus != null && focus.Contains(engine.Pid))
			{
				focusPeakByAdapter[engine.Luid] = Math.Max(focusPeakByAdapter.GetValueOrDefault(engine.Luid), percent);
			}
		}
		Dictionary<long, double> peakByAdapter = _peakByAdapter ??= new();
		peakByAdapter.Clear();
		foreach (var (engine, percent) in loadByEngine)
		{
			peakByAdapter[engine.Luid] = Math.Max(peakByAdapter.GetValueOrDefault(engine.Luid), Math.Clamp(percent, 0.0, 100.0));
		}
		foreach (long luid in focusPeakByAdapter.Keys)
		{
			peakByAdapter.TryAdd(luid, 0.0);
		}
		GpuAdapterLoad[] adapterLoads = new GpuAdapterLoad[peakByAdapter.Count];
		int adapterIndex = 0;
		foreach (var (luid, percent) in peakByAdapter)
		{
			adapterLoads[adapterIndex++] = new GpuAdapterLoad(luid, percent, Math.Clamp(focusPeakByAdapter.GetValueOrDefault(luid), 0.0, 100.0));
		}
		Array.Sort(adapterLoads, static (left, right) => left.Luid.CompareTo(right.Luid));
		return adapterLoads;
	}

	public static GpuAdapterLoad? SelectPrimaryLoad(IReadOnlyList<GpuAdapterLoad> samples, long? preferredAdapter = null)
	{
		GpuAdapterLoad? highestFocusLoad = null;
		GpuAdapterLoad? highestLoad = null;
		GpuAdapterLoad? preferredLoad = null;
		foreach (GpuAdapterLoad sample in samples)
		{
			if (sample.FocusPercent > 0.0 && (!highestFocusLoad.HasValue || sample.FocusPercent > highestFocusLoad.Value.FocusPercent))
			{
				highestFocusLoad = sample;
			}
			if (!highestLoad.HasValue || sample.Percent > highestLoad.Value.Percent)
			{
				highestLoad = sample;
			}
			if (sample.Luid == preferredAdapter)
			{
				preferredLoad = sample;
			}
		}
		if (highestFocusLoad.HasValue)
		{
			return highestFocusLoad;
		}
		if (preferredLoad.HasValue && highestLoad.HasValue &&
			highestLoad.Value.Percent - preferredLoad.Value.Percent <= PreferredAdapterTolerancePercent)
		{
			return preferredLoad;
		}
		return highestLoad;
	}
}
