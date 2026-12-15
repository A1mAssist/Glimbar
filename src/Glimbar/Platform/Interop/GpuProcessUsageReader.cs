using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal sealed class GpuProcessUsageReader
{
	public struct GpuAdapterInfo
	{
		public uint AdapterHandle;

		public uint LuidLowPart;

		public int LuidHighPart;

		public uint SourceCount;

		public int PrecisePresentRegionsPreferred;
	}

	private struct D3dkmtEnumAdapters
	{
		public uint Count;

		public unsafe GpuAdapterInfo* Adapters;
	}

	private struct D3dkmtCloseAdapterHandle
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

	private static readonly TimeSpan AdapterRefreshInterval = TimeSpan.FromMinutes(1L);

	private readonly object _gate = new object();

	private (uint Low, int High, uint[] Nodes)[] _encoderNodes = Array.Empty<(uint, int, uint[])>();

	private DateTime _lastRefresh = DateTime.MinValue;

	private const int StatisticsBufferSize = 4096;
	private const int ResultOffset = 24;
	private const int NodeIdOffset = 800;
	private const int AdapterStatistics = 0;
	private const int ProcessNodeStatistics = 6;
	private const int NodeMetadata = 25;
	private const uint NodeMetadataSize = 78;
	private const int NodeBufferSize = 512;
	private const int VideoEncodeEngine = 3;
	private const uint ProcessQueryInformation = 1024;

	public long ReadProcessVideoEncodeTime(int processId)
	{
		var adapters = GetEncoderNodes();
		if (adapters.Length == 0)
			return 0;
		nint process = OpenProcess(ProcessQueryInformation, false, (uint)processId);
		if (process == 0)
			return -1;
		try
		{
			long total = 0;
			foreach (var (low, high, nodes) in adapters)
			{
				foreach (uint node in nodes)
					total += ReadProcessNodeTime(process, low, high, node) ?? 0;
			}
			return total;
		}
		finally
		{
			CloseHandle(process);
		}
	}

	private (uint Low, int High, uint[] Nodes)[] GetEncoderNodes()
	{
		lock (_gate)
		{
			if (DateTime.UtcNow - _lastRefresh < AdapterRefreshInterval)
			{
				return _encoderNodes;
			}
			_lastRefresh = DateTime.UtcNow;
			try
			{
				_encoderNodes = EnumerateEncoderNodes();
			}
			catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
			{
				AppLogger.Log("GPU encode time unavailable: " + exception.Message);
				_encoderNodes = Array.Empty<(uint, int, uint[])>();
			}
			return _encoderNodes;
		}
	}

	private unsafe static (uint Low, int High, uint[] Nodes)[] EnumerateEncoderNodes()
	{
		D3dkmtEnumAdapters query = default;
		if (D3DKMTEnumAdapters2(ref query) != 0 || query.Count == 0)
		{
			return Array.Empty<(uint, int, uint[])>();
		}
		GpuAdapterInfo[] adapters = new GpuAdapterInfo[query.Count];
		fixed (GpuAdapterInfo* adapterBuffer = adapters)
		{
			query.Adapters = adapterBuffer;
			if (D3DKMTEnumAdapters2(ref query) != 0)
			{
				return Array.Empty<(uint, int, uint[])>();
			}
		}
		List<(uint, int, uint[])> encoders = new List<(uint, int, uint[])>();
		Span<GpuAdapterInfo> available = adapters.AsSpan(0, (int)query.Count);
		for (int index = 0; index < available.Length; index++)
		{
			GpuAdapterInfo adapter = available[index];
			try
			{
				List<uint> nodes = new List<uint>();
				uint nodeCount = GetNodeCount(adapter);
				for (uint node = 0u; node < nodeCount; node++)
				{
					if (GetEngineType(adapter.AdapterHandle, node) == VideoEncodeEngine)
					{
						nodes.Add(node);
					}
				}
				if (nodes.Count > 0)
				{
					encoders.Add((adapter.LuidLowPart, adapter.LuidHighPart, nodes.ToArray()));
				}
			}
			finally
			{
				D3dkmtCloseAdapterHandle closeRequest = new D3dkmtCloseAdapterHandle
				{
					Handle = adapter.AdapterHandle
				};
				D3DKMTCloseAdapter(ref closeRequest);
			}
		}
		return encoders.ToArray();
	}

	private unsafe static uint GetNodeCount(GpuAdapterInfo adapter)
	{
		byte* statistics = stackalloc byte[StatisticsBufferSize];
		new Span<byte>(statistics, StatisticsBufferSize).Clear();
		*(int*)statistics = AdapterStatistics;
		((int*)statistics)[1] = (int)adapter.LuidLowPart;
		((int*)statistics)[2] = adapter.LuidHighPart;
		if (D3DKMTQueryStatistics(statistics) != 0)
		{
			return 0u;
		}
		return ((uint*)(statistics + ResultOffset))[1];
	}

	private unsafe static long? ReadProcessNodeTime(nint process, uint luidLow, int luidHigh, uint nodeId)
	{
		byte* statistics = stackalloc byte[StatisticsBufferSize];
		new Span<byte>(statistics, StatisticsBufferSize).Clear();
		*(int*)statistics = ProcessNodeStatistics;
		((int*)statistics)[1] = (int)luidLow;
		((int*)statistics)[2] = luidHigh;
		*(nint*)(statistics + 16) = process;
		*(int*)(statistics + NodeIdOffset) = (int)nodeId;
		if (D3DKMTQueryStatistics(statistics) != 0)
		{
			return null;
		}
		return *(long*)(statistics + ResultOffset);
	}

	private unsafe static int GetEngineType(uint adapterHandle, uint nodeId)
	{
		byte* nodeMetadata = stackalloc byte[NodeBufferSize];
		new Span<byte>(nodeMetadata, NodeBufferSize).Clear();
		*(uint*)nodeMetadata = nodeId;
		D3dkmtQueryAdapterInfo query = new D3dkmtQueryAdapterInfo
		{
			Adapter = adapterHandle,
			Type = NodeMetadata,
			Data = (nint)nodeMetadata,
			Size = NodeMetadataSize
		};
		if (D3DKMTQueryAdapterInfo(ref query) != 0)
		{
			return -1;
		}
		return ((int*)nodeMetadata)[1];
	}

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTEnumAdapters2")]
	private static extern int D3DKMTEnumAdapters2(ref D3dkmtEnumAdapters adapters);

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTCloseAdapter")]
	private static extern int D3DKMTCloseAdapter(ref D3dkmtCloseAdapterHandle adapter);

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTQueryAdapterInfo")]
	private static extern int D3DKMTQueryAdapterInfo(ref D3dkmtQueryAdapterInfo query);

	[DllImport("gdi32.dll", EntryPoint = "D3DKMTQueryStatistics")]
	private unsafe static extern int D3DKMTQueryStatistics(byte* statistics);

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
	private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);
}
