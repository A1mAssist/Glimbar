using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Vortice.DXGI;

namespace Glimbar.Platform.Interop;

internal sealed class GpuTemperatureReader : IDisposable
{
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

	private readonly List<(uint Handle, long Luid)> _adapters = new List<(uint, long)>();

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
					return ReadTemperature(adapter.Handle);
			}
		}
		ulong maxTemperature = 0uL;
		foreach (var adapter in _adapters)
		{
			maxTemperature = Math.Max(maxTemperature, ReadTemperature(adapter.Handle));
		}
		return maxTemperature;
	}

	private ulong ReadTemperature(uint adapterHandle)
	{
		GpuAdapterPerfData performance = default;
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
			int status = D3DKMTQueryAdapterInfo(ref query);
			if (status == 0)
			{
				performance = Marshal.PtrToStructure<GpuAdapterPerfData>(buffer);
			}
			if (_reportedAdapters.Add(adapterHandle))
			{
				AppLogger.Log($"GPU temperature: adapter {adapterHandle} (LUID 0x{_adapters.Find(((uint Handle, long Luid) adapter) => adapter.Handle == adapterHandle).Luid:X}) answers 0x{status:X8}, {(double)performance.TemperatureTenths / 10.0:0.0} °C, fan {performance.FanRpm} rpm");
			}
			return (status == 0) ? performance.TemperatureTenths : 0u;
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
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
							_adapters.Add((openRequest.Handle, adapterLuid));
						}
					}
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("GPU temperature unavailable: " + exception.Message);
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
