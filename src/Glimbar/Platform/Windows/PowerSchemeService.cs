using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Glimbar.App;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Platform.Windows;

internal static class PowerSchemeService
{
	private const uint AccessScheme = 16u;

	private const int MaxSchemes = 64;

	public unsafe static (IReadOnlyList<PowerPlan> Plans, Guid Active) GetPlansAndActiveScheme()
	{
		try
		{
			List<PowerPlan> plans = new List<PowerPlan>();
			Guid schemeId = default;
			for (uint index = 0u; index < MaxSchemes; index++)
			{
				uint guidSize = (uint)sizeof(Guid);
				if (PowerEnumerate(0, 0, 0, AccessScheme, index, &schemeId, ref guidSize) != 0)
				{
					break;
				}
				string planName = ReadPlanName(schemeId);
				if (planName != null && planName.Length > 0)
				{
					plans.Add(new PowerPlan(schemeId, planName));
				}
			}
			return (Plans: plans, Active: ReadActiveScheme());
		}
		catch (Exception exception) when (exception is DllNotFoundException || exception is EntryPointNotFoundException)
		{
			return (Plans: Array.Empty<PowerPlan>(), Active: Guid.Empty);
		}
	}

	public static bool TrySetActiveScheme(Guid schemeId)
	{
		uint errorCode = PowerSetActiveScheme(0, ref schemeId);
		if (errorCode != 0)
		{
			AppLogger.Log($"Power plans: Windows refused the change ({errorCode})");
		}
		return errorCode == 0;
	}

	private unsafe static Guid ReadActiveScheme()
	{
		if (PowerGetActiveScheme(0, out var ptr) != 0 || ptr == null)
		{
			return Guid.Empty;
		}
		Guid result = *ptr;
		LocalFree((nint)ptr);
		return result;
	}

	private unsafe static string ReadPlanName(Guid schemeId)
	{
		uint bufferSize = 0u;
		PowerReadFriendlyName(0, ref schemeId, 0, 0, null, ref bufferSize);
		if (bufferSize < 2)
		{
			return "";
		}
		byte[] nameBytes = new byte[bufferSize];
		fixed (byte* buffer = nameBytes)
		{
			if (PowerReadFriendlyName(0, ref schemeId, 0, 0, buffer, ref bufferSize) != 0)
			{
				return "";
			}
		}
		return Encoding.Unicode.GetString(nameBytes).TrimEnd('\0').Trim();
	}

	[DllImport("powrprof.dll", EntryPoint = "PowerEnumerate")]
	private unsafe static extern uint PowerEnumerate(nint rootPowerKey, nint schemeGuid, nint subKey, uint accessFlags, uint index, Guid* buffer, ref uint bufferSize);

	[DllImport("powrprof.dll", EntryPoint = "PowerReadFriendlyName")]
	private unsafe static extern uint PowerReadFriendlyName(nint rootPowerKey, ref Guid schemeGuid, nint subKey, nint name, byte* buffer, ref uint bufferSize);

	[DllImport("powrprof.dll", EntryPoint = "PowerGetActiveScheme")]
	private unsafe static extern uint PowerGetActiveScheme(nint userRootPowerKey, out Guid* activePolicyGuid);

	[DllImport("powrprof.dll", EntryPoint = "PowerSetActiveScheme")]
	private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

	[DllImport("kernel32.dll", EntryPoint = "LocalFree")]
	private static extern nint LocalFree(nint memory);
}
