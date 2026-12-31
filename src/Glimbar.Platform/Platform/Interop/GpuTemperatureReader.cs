using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace Glimbar.Platform.Interop;

internal sealed class GpuTemperatureReader : IDisposable
{
	internal readonly record struct GpuAdapterPerformance(float? TemperatureCelsius, float? PowerPercent, int? FanRpm);

	private readonly record struct AdapterState(uint Handle, long Luid, long DedicatedVideoMemory);

	public struct GpuAdapterLuid
	{
		public uint LowPart;

		public int HighPart;
	}

	private struct D3dkmtOpenAdapter
	{
		public GpuAdapterLuid Luid;

		public uint Handle;
	}

	private struct D3dkmtCloseAdapter
	{
		public uint Handle;
	}

	private struct D3dkmtQueryAdapterInfo
	{
		public uint Adapter;

		public int Type;

		public nint Data;

		public uint Size;
	}

	private struct GpuAdapterPerfData
	{
		public GpuAdapterPerfData() { }

		public uint PhysicalAdapterIndex = default;

		public ulong MemoryFrequency = default;

		public ulong MaxMemoryFrequency = default;

		public ulong MaxOverclockedMemoryFrequency = default;

		public ulong MemoryBandwidth = default;

		public ulong PcieBandwidth = default;

		public uint FanRpm = default;

		public uint Power = default;

		public uint TemperatureTenths = default;

		public byte PowerState = default;
	}

	private const int AdapterPerformanceData = 62;

	private readonly List<AdapterState> _adapters = new List<AdapterState>();

	private bool _initialized;

	private readonly HashSet<uint> _reportedAdapters = new HashSet<uint>();

	public ulong ReadTemperatureTenthsCelsius(long? adapterLuid = null)
	{
		if (!_initialized)
		{
			OpenAdapters();
		}
		if (adapterLuid is long requestedLuid)
		{
			foreach (var adapter in _adapters)
			{
				if (adapter.Luid == requestedLuid)
					return TryQueryPerformance(adapter.Handle, out var requestedPerformance, out _) ? requestedPerformance.TemperatureTenths : 0uL;
			}
		}
		ulong maxTemperature = 0uL;
		foreach (var adapter in _adapters)
		{
			if (TryQueryPerformance(adapter.Handle, out var performance, out _))
				maxTemperature = Math.Max(maxTemperature, performance.TemperatureTenths);
		}
		return maxTemperature;
	}

	public GpuAdapterPerformance ReadPerformance(long? adapterLuid = null)
	{
		if (!_initialized)
			OpenAdapters();
		GpuAdapterPerfData? selected = null;
		foreach (AdapterState adapter in _adapters)
		{
			if (adapterLuid is long requested && adapter.Luid != requested)
				continue;
			if (!TryQueryPerformance(adapter.Handle, out GpuAdapterPerfData performance, out _))
				continue;
			if (adapterLuid is long)
				return DecodePerformance(performance);
			if (selected is null || performance.TemperatureTenths > selected.Value.TemperatureTenths)
				selected = performance;
		}
		return selected is { } value ? DecodePerformance(value) : default;
	}

	public long? ReadDedicatedMemoryBytes(long? adapterLuid = null)
	{
		if (!_initialized)
			OpenAdapters();
		if (adapterLuid is long requested)
		{
			foreach (AdapterState adapter in _adapters)
			{
				if (adapter.Luid == requested)
					return adapter.DedicatedVideoMemory > 0 ? adapter.DedicatedVideoMemory : null;
			}
			return null;
		}
		long capacity = 0;
		foreach (AdapterState adapter in _adapters)
			capacity = Math.Max(capacity, adapter.DedicatedVideoMemory);
		return capacity > 0 ? capacity : null;
	}

	private static GpuAdapterPerformance DecodePerformance(in GpuAdapterPerfData performance)
	{
		float? temperature = performance.TemperatureTenths is > 0u and <= 1500u
			? performance.TemperatureTenths / 10f : null;
		// D3DKMT_ADAPTER_PERFDATA reports power in tenths of a percentage.
		float? power = performance.Power is > 0u and <= 1000u
			? performance.Power / 10f : null;
		int? fan = performance.FanRpm is > 0u and <= 20000u
			? (int)performance.FanRpm : null;
		return new GpuAdapterPerformance(temperature, power, fan);
	}

	private bool TryQueryPerformance(uint adapterHandle, out GpuAdapterPerfData performance, out int status)
	{
		performance = default;
		int size = Marshal.SizeOf<GpuAdapterPerfData>();
		nint buffer = Marshal.AllocHGlobal(size);
		try
		{
			Marshal.StructureToPtr(performance, buffer, fDeleteOld: false);
			D3dkmtQueryAdapterInfo query = new D3dkmtQueryAdapterInfo
			{
				Adapter = adapterHandle,
				Type = AdapterPerformanceData,
				Data = buffer,
				Size = (uint)size
			};
			status = D3DKMTQueryAdapterInfo(ref query);
			if (status == 0)
			{
				performance = Marshal.PtrToStructure<GpuAdapterPerfData>(buffer);
			}
			if (_reportedAdapters.Add(adapterHandle))
			{
				long luid = 0;
				foreach (AdapterState adapter in _adapters)
				{
					if (adapter.Handle == adapterHandle)
					{
						luid = adapter.Luid;
						break;
					}
				}
				PlatformLog.Log($"GPU sensor: adapter {adapterHandle} (LUID 0x{luid:X}) answers 0x{status:X8}, {(double)performance.TemperatureTenths / 10.0:0.0} °C, power {performance.Power / 10.0:0.0}%, fan {performance.FanRpm} rpm");
			}
			return status == 0;
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
	}

	internal static long DecodeDedicatedMemoryBytes(in AdapterDescription1 description)
	{
		// Casting PointerUSize directly to long selects its uint conversion and overflows at 4 GiB.
		ulong bytes = description.DedicatedVideoMemory;
		return bytes <= long.MaxValue ? (long)bytes : 0;
	}

	private void OpenAdapters()
	{
		_initialized = true;
		try
		{
			using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
			IDXGIAdapter1 adapter;
			for (uint adapterIndex = 0u; factory.EnumAdapters1(adapterIndex, out adapter).Success; adapterIndex++)
			{
				using (adapter)
				{
					AdapterDescription1 description = adapter.Description1;
					if ((description.Flags & AdapterFlags.Software) == 0)
					{
						D3dkmtOpenAdapter openRequest = new D3dkmtOpenAdapter
						{
							Luid = new GpuAdapterLuid
							{
								LowPart = description.Luid.LowPart,
								HighPart = description.Luid.HighPart
							}
						};
						long adapterLuid = (long)(((ulong)(uint)description.Luid.HighPart << 32) | description.Luid.LowPart);
						if (D3DKMTOpenAdapterFromLuid(ref openRequest) == 0)
						{
							_adapters.Add(new AdapterState(openRequest.Handle, adapterLuid, DecodeDedicatedMemoryBytes(description)));
						}
					}
				}
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("GPU temperature unavailable: " + exception.Message);
		}
	}

	public void Dispose()
	{
		foreach (var adapter in _adapters)
		{
			D3dkmtCloseAdapter closeRequest = new D3dkmtCloseAdapter
			{
				Handle = adapter.Handle
			};
			D3DKMTCloseAdapter(ref closeRequest);
		}
		_adapters.Clear();
	}

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTOpenAdapterFromLuid")]
	private static extern int D3DKMTOpenAdapterFromLuid(ref D3dkmtOpenAdapter luid);

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTCloseAdapter")]
	private static extern int D3DKMTCloseAdapter(ref D3dkmtCloseAdapter adapter);

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTQueryAdapterInfo")]
	private static extern int D3DKMTQueryAdapterInfo(ref D3dkmtQueryAdapterInfo query);
}
