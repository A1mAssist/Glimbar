using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Windows;

internal static class PowerModeService
{
	private static readonly Guid Balanced = Guid.Empty;

	private static readonly Guid PowerEfficiency = new Guid("961cc777-2547-f6f2-7d9d-e2a3f5ca9b56");

	private static readonly Guid BetterPerformance = new Guid("3af9b8d9-7c97-431d-ad78-34a8bfea439f");

	private static readonly Guid BestPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

	private static readonly (Guid Id, string Name)[] PowerModes = new (Guid, string)[4]
	{
		(PowerEfficiency, "Best power efficiency"),
		(Balanced, "Balanced"),
		(BetterPerformance, "Better performance"),
		(BestPerformance, "Best performance")
	};

	public static readonly (string Name, string Label)[] ModeOptions = new (string, string)[3]
	{
		("Best power efficiency", "Battery"),
		("Balanced", "Balanced"),
		("Best performance", "Performance")
	};

	public static string? GetActiveModeName()
	{
		try
		{
			if (PowerGetActualOverlayScheme(out var activeScheme) != 0)
			{
				return null;
			}
			return PowerModes.FirstOrDefault(((Guid Id, string Name) mode) => mode.Id == activeScheme).Name ?? "Balanced";
		}
		catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
		{
			return null;
		}
	}

	public static string? CycleToNextMode()
	{
		try
		{
			if (PowerGetActualOverlayScheme(out var activeScheme) != 0)
			{
				return null;
			}
			int activeIndex = Array.FindIndex(PowerModes, ((Guid Id, string Name) mode) => mode.Id == activeScheme);
			for (int offset = 1; offset <= PowerModes.Length; offset++)
			{
				var candidate = PowerModes[(Math.Max(activeIndex, 0) + offset) % PowerModes.Length];
				var (schemeId, _) = candidate;
				if (PowerSetActiveOverlayScheme(ref schemeId) == 0)
				{
					return candidate.Name;
				}
			}
			return null;
		}
		catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
		{
			return null;
		}
	}

	public static bool TrySetMode(string modeName)
	{
		try
		{
			var selected = PowerModes.FirstOrDefault(((Guid Id, string Name) mode) => mode.Name == modeName);
			if (selected.Name == null)
			{
				return false;
			}
			var (schemeId, _) = selected;
			return PowerSetActiveOverlayScheme(ref schemeId) == 0;
		}
		catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
		{
			return false;
		}
	}

	[DllImport("powrprof.dll", EntryPoint = "PowerGetActualOverlayScheme")]
	private static extern uint PowerGetActualOverlayScheme(out Guid schemeGuid);

	[DllImport("powrprof.dll", EntryPoint = "PowerSetActiveOverlayScheme")]
	private static extern uint PowerSetActiveOverlayScheme(ref Guid schemeGuid);
}
