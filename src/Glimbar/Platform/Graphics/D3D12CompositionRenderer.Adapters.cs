using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Rules;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D12;

namespace Glimbar.Platform.Graphics;

public sealed partial class D3D12CompositionRenderer
{
	private static IDXGIAdapter1 SelectAdapter(IDXGIFactory4 factory, nint hwnd, out bool isSoftware)
	{
		if (_testGraphicsMode == "none")
		{
			throw new GraphicsCaptureException("Test: no graphics adapter.");
		}
		List<IDXGIAdapter1> adapters = EnumerateAdapters(factory);
		try
		{
			GraphicsAdapter[] ranked = RankAdapters(factory, adapters, hwnd, out var windowsGpuChoice);
			bool hasHardwareCandidate = ranked.Any(adapter => adapter.RunsIsland);
			bool allowSoftware = !_adapterFallbackAttempted || IsSoftwareRenderingForced();
			if (!hasHardwareCandidate & allowSoftware)
			{
				for (int index = 0; index < ranked.Length; index++)
				{
					if (ranked[index].IsSoftware)
					{
						ranked[index].RunsIsland = IsD3D12Supported(adapters[index]);
					}
				}
			}
			int selectedIndex = GraphicsAdapterSelector.SelectPreferredIndex(ranked, allowSoftware);
			if (selectedIndex == -1)
			{
				throw new GraphicsCaptureException("No graphics adapter here can run Direct3D 12 (" + JoinAdapterDescriptions(adapters) + ").");
			}
			LogAdapterChoice(windowsGpuChoice, ranked[selectedIndex], adapters[selectedIndex].Description1.Description);
			isSoftware = ranked[selectedIndex].IsSoftware;
			IDXGIAdapter1 selectedAdapter = adapters[selectedIndex];
			adapters.RemoveAt(selectedIndex);
			return selectedAdapter;
		}
		finally
		{
			foreach (IDXGIAdapter1 unusedAdapter in adapters)
			{
				unusedAdapter?.Dispose();
			}
		}
	}

	private static GraphicsAdapter[] RankAdapters(IDXGIFactory4 factory, List<IDXGIAdapter1> adapters, nint hwnd, out WindowsGpuChoice gpuChoice)
	{
		bool forceSoftware = _testGraphicsMode == "software" || IsSoftwareRenderingForced();
		nint monitor = Win32NativeApi.MonitorFromWindow(hwnd, 2u);
		gpuChoice = ReadWindowsGpuPreference();
		Luid? preferred = FindPreferredLuid(factory, gpuChoice);
		var ranked = new GraphicsAdapter[adapters.Count];
		for (int index = 0; index < ranked.Length; index++)
		{
			var adapter = adapters[index];
			bool software = IsSoftwareAdapter(adapter);
			ranked[index] = new GraphicsAdapter(software,
				!software && !forceSoftware && !IsFailedAdapter(FormatAdapterKey(adapter)),
				!software && AdapterCoversOutput(adapter, monitor),
				!software && preferred is Luid luid && adapter.Description1.Luid.Equals(luid));
		}
		return ranked;
	}

	public string? GetPreferredAdapterChange()
	{
		if (!_initialized || _disposed || UsesSoftwareAdapter || _device == null || _targetHwnd == 0 || IsDeviceLost())
		{
			return null;
		}
		if (TestAdapterMove && !_testMoveApplied)
		{
			_testMoveApplied = true;
			return "a test (GLIMBAR_TEST_CHIP_MOVE)";
		}
		try
		{
			using IDXGIFactory4 factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(debug: false);
			List<IDXGIAdapter1> adapters = EnumerateAdapters(factory);
			try
			{
				GraphicsAdapter[] ranked = RankAdapters(factory, adapters, _targetHwnd, out var _);
				Luid currentLuid = _device.Adapter.Description1.Luid;
				int currentIndex = adapters.FindIndex(adapter => adapter.Description1.Luid.Equals(currentLuid));
				bool allowSoftware = !_adapterFallbackAttempted || IsSoftwareRenderingForced();
				if (!GraphicsAdapterSelector.IsBetterAdapter(ranked, currentIndex, allowSoftware))
				{
					return null;
				}
				int preferredIndex = GraphicsAdapterSelector.SelectPreferredIndex(ranked, allowSoftware);
				return ranked[preferredIndex].UserChose ? ("Windows' graphics settings ask for " + adapters[preferredIndex].Description1.Description.Trim()) : ("the screen is plugged into " + adapters[preferredIndex].Description1.Description.Trim() + " now");
			}
			finally
			{
				foreach (IDXGIAdapter1 enumeratedAdapter in adapters)
				{
					enumeratedAdapter?.Dispose();
				}
			}
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidOperationException)
		{
			return null;
		}
	}

	public void SwitchAdapter(string reason)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		string previousAdapter = AdapterName.Trim();
		nint hwnd = _targetHwnd;
		int width = Width;
		int height = Height;
		ReleasePipeline();
		Initialize(hwnd, width, height);
		DeviceGeneration++;
		AppLogger.Log($"Graphics: moved from {previousAdapter} to {AdapterName.Trim()}: {reason}");
	}

	private static List<IDXGIAdapter1> EnumerateAdapters(IDXGIFactory4 factory)
	{
		List<IDXGIAdapter1> adapters = new List<IDXGIAdapter1>();
		IDXGIFactory6? preferenceFactory = factory.QueryInterfaceOrNull<IDXGIFactory6>();
		if (preferenceFactory is not null)
		{
			using (preferenceFactory)
			{
				IDXGIAdapter1? adapter;
				for (uint preferenceIndex = 0u; preferenceFactory.EnumAdapterByGpuPreference<IDXGIAdapter1>(preferenceIndex, GpuPreference.MinimumPower, out adapter).Success; preferenceIndex++)
				{
					if (adapter is not null)
					{
						adapters.Add(adapter);
					}
				}
			}
		}
		if (adapters.Count == 0)
		{
			IDXGIAdapter1 fallbackAdapter;
			for (uint adapterIndex = 0u; factory.EnumAdapters1(adapterIndex, out fallbackAdapter).Success; adapterIndex++)
			{
				if (fallbackAdapter is not null)
				{
					adapters.Add(fallbackAdapter);
				}
			}
		}
		if (!adapters.Exists(IsSoftwareAdapter) && factory.EnumWarpAdapter<IDXGIAdapter1>(out IDXGIAdapter1? warpAdapter).Success && warpAdapter is not null)
		{
			adapters.Add(warpAdapter);
		}
		return adapters;
	}

	private static bool IsSoftwareAdapter(IDXGIAdapter1 adapter)
	{
		return (adapter.Description1.Flags & AdapterFlags.Software) != 0;
	}

	private static WindowsGpuChoice ReadWindowsGpuPreference()
	{
		string? environmentVariable = Environment.GetEnvironmentVariable("GLIMBAR_TEST_GPU_PREFERENCE");
		if (!string.IsNullOrEmpty(environmentVariable))
		{
			return GpuPreferenceReader.Parse(environmentVariable);
		}
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\DirectX\\UserGpuPreferences");
			if (registryKey == null)
			{
				return WindowsGpuChoice.None;
			}
			string? executableName = GpuPreferenceReader.FindExecutable(registryKey.GetValueNames(), Environment.ProcessPath ?? "", WindowsPackageIdentity.PackageFamilyName);
			return (executableName != null) ? GpuPreferenceReader.Parse(registryKey.GetValue(executableName) as string) : WindowsGpuChoice.None;
		}
		catch (Exception exception) when (exception is SecurityException or IOException or UnauthorizedAccessException)
		{
			return WindowsGpuChoice.None;
		}
	}

	private static Luid? FindPreferredLuid(IDXGIFactory4 factory, WindowsGpuChoice gpuChoice)
	{
		if (gpuChoice == WindowsGpuChoice.None)
		{
			return null;
		}
		using IDXGIFactory6? preferenceFactory = factory.QueryInterfaceOrNull<IDXGIFactory6>();
		GpuPreference gpuPreference = gpuChoice switch
		{
			WindowsGpuChoice.PowerSaving => GpuPreference.MinimumPower,
			WindowsGpuChoice.HighPerformance => GpuPreference.HighPerformance,
			_ => GpuPreference.Unspecified,
		};
		IDXGIAdapter1? adapter;
		for (uint adapterIndex = 0u; preferenceFactory?.EnumAdapterByGpuPreference<IDXGIAdapter1>(adapterIndex, gpuPreference, out adapter).Success ?? factory.EnumAdapters1(adapterIndex, out adapter).Success; adapterIndex++)
		{
			if (adapter is null)
			{
				break;
			}
			using (adapter)
			{
				if (!IsSoftwareAdapter(adapter))
				{
					return adapter.Description1.Luid;
				}
			}
		}
		return null;
	}

	private static void LogAdapterChoice(WindowsGpuChoice gpuChoice, GraphicsAdapter adapter, string reason)
	{
		string description;
		if (gpuChoice != WindowsGpuChoice.None)
		{
			if (!adapter.UserChose)
			{
				description = $"Windows' graphics settings ask for {gpuChoice} for Glimbar, but that chip cannot draw the island: drawing on {reason.Trim()}";
			}
			else
			{
				description = $"Windows' graphics settings ask for {gpuChoice} for Glimbar: drawing on {reason.Trim()}";
			}
		}
		else
		{
			description = "";
		}
		if (description != _lastAdapterDescription)
		{
			_lastAdapterDescription = description;
			if (description.Length > 0)
			{
				AppLogger.Log(description);
			}
		}
	}

	private static bool AdapterCoversOutput(IDXGIAdapter1 adapter, nint outputHwnd)
	{
		if (outputHwnd == 0)
		{
			return false;
		}
		try
		{
			IDXGIOutput output;
			for (uint outputIndex = 0u; adapter.EnumOutputs(outputIndex, out output).Success; outputIndex++)
			{
				using (output)
				{
					if (output.Description.Monitor == outputHwnd)
					{
						return true;
					}
				}
			}
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidOperationException)
		{
			return false;
		}
		return false;
	}

	private static bool IsD3D12Supported(IDXGIAdapter1 adapter)
	{
		try
		{
			return D3D12.IsSupported(adapter);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static string JoinAdapterDescriptions(List<IDXGIAdapter1> adapters)
	{
		if (adapters.Count != 0)
		{
			return string.Join(", ", adapters.Select((IDXGIAdapter1 adapter) => adapter.Description1.Description.Trim()));
		}
		return "Windows lists none";
	}
}
