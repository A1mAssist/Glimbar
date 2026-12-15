using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class GraphicsAdapterSelector
{
	public const int NoAdapterIndex = -1;

	private const int _dxgiUnsupportedHresult = -2005270524;

	private const int _noInterfaceHresult = -2147467262;

	public static int SelectPreferredIndex(IReadOnlyList<GraphicsAdapter> adapters, bool allowSoftware = true)
	{
		for (int index = 0; index < adapters.Count; index++)
		{
			GraphicsAdapter adapter = adapters[index];
			if (adapter.UserChose && adapter.RunsIsland && !adapter.IsSoftware)
			{
				return index;
			}
		}
		for (int index = 0; index < adapters.Count; index++)
		{
			GraphicsAdapter adapter = adapters[index];
			if (adapter.DrivesScreen && adapter.RunsIsland && !adapter.IsSoftware)
			{
				return index;
			}
		}
		int softwareFallbackIndex = -1;
		for (int index = 0; index < adapters.Count; index++)
		{
			GraphicsAdapter adapter = adapters[index];
			if (adapter.RunsIsland)
			{
				if (!adapter.IsSoftware)
				{
					return index;
				}
				if (allowSoftware && softwareFallbackIndex == -1)
				{
					softwareFallbackIndex = index;
				}
			}
		}
		return softwareFallbackIndex;
	}

	public static bool IsBetterAdapter(IReadOnlyList<GraphicsAdapter> adapters, int index, bool allowSoftware = true)
	{
		if (index < 0 || index >= adapters.Count)
		{
			return false;
		}
		GraphicsAdapter currentAdapter = adapters[index];
		if (currentAdapter.IsSoftware || (currentAdapter.UserChose && currentAdapter.RunsIsland))
		{
			return false;
		}
		int preferredIndex = SelectPreferredIndex(adapters, allowSoftware);
		if (preferredIndex == -1 || preferredIndex == index || adapters[preferredIndex].IsSoftware)
		{
			return false;
		}
		if (!adapters[preferredIndex].UserChose)
		{
			if (adapters[preferredIndex].DrivesScreen)
			{
				return !currentAdapter.DrivesScreen;
			}
			return false;
		}
		return true;
	}

	public static bool IsKnownAdapterFailure(int hresult)
	{
		if (hresult == -2147467262 || hresult == -2005270524)
		{
			return true;
		}
		return false;
	}
}
