using System;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Graphics;

internal static class GpuTraceSession
{
	[StructLayout(LayoutKind.Explicit, Size = 448)]
	public struct EventTraceLogfile
	{
		[FieldOffset(0)]
		public nint LogFileName;

		[FieldOffset(8)]
		public nint LoggerName;

		[FieldOffset(28)]
		public uint ProcessTraceMode;

		[FieldOffset(424)]
		public nint EventRecordCallback;

		[FieldOffset(440)]
		public nint Context;
	}

	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	public delegate void EventRecordCallback(nint eventRecord);

	private struct EventFilterDescriptor
	{
		public ulong DataPointer;

		public uint Size;

		public uint Type;
	}

	private struct EnableTraceParameters
	{
		public EnableTraceParameters() { }

		public uint Version;

		public uint EnableProperty = default;

		public uint ControlFlags = default;

		public Guid SourceId = default;

		public nint EnableFilterDescriptor;

		public uint FilterDescriptorCount;
	}

	public const uint ErrorSuccess = 0u;

	public const uint ErrorAccessDenied = 5u;

	public const uint ErrorInvalidParameter = 87u;

	public const uint ErrorAlreadyExists = 183u;

	public const uint ErrorWmiInstanceNotFound = 4201u;

	public const uint WnodeFlagTracedGuid = 131072u;

	public const uint EventTraceRealTimeMode = 256u;

	public const uint EventTraceControlStop = 1u;

	public const uint EventControlCodeEnableProvider = 1u;

	public const byte TraceLevelInformation = 4;

	public const uint ProcessTraceModeRealTime = 256u;

	public const uint ProcessTraceModeEventRecord = 268435456u;

	public const uint ProcessTraceModeRawTimestamp = 4096u;

	private const uint EventFilterTypeEventId = 2147484160u;

	private const uint EnableTraceParametersVersion2 = 2u;

	public const ulong InvalidProcessTraceHandle = ulong.MaxValue;

	private const int TracePropertiesSizeBytes = 120;

	private const int NameBufferSizeBytes = 2048;

	private const int WnodeBufferSizeOffset = 0;

	private const int WnodeClientContextOffset = 40;

	private const int WnodeFlagsOffset = 44;

	private const int TraceBufferSizeOffset = 48;

	private const int MinimumBuffersOffset = 52;

	private const int MaximumBuffersOffset = 56;

	private const int LogFileModeOffset = 64;

	private const int FlushTimerOffset = 68;

	private const int LogFileNameOffsetFieldPosition = 112;

	private const int LoggerNameOffsetFieldPosition = 116;

	public const int FlushIntervalMs = 100;

	private const uint MillisecondFlushMode = 16u;

	public const int EventProcessIdOffset = 12;

	public const int EventTimestampOffset = 16;

	public const int EventProviderIdOffset = 24;

	public const int EventIdOffset = 40;

	public const int EventHeaderFlagsOffset = 4;

	public const ushort EventHeaderFlag32BitHeader = 32;

	public const int EventUserDataLengthOffset = 86;

	public const int EventUserDataPointerOffset = 96;

	public static nint AllocateTraceProperties(bool useMillisecondFlush = true)
	{
		int bufferSize = 4216;
		nint properties = Marshal.AllocHGlobal(bufferSize);
		for (int index = 0; index < bufferSize; index += 8)
		{
			Marshal.WriteInt64(properties, index, 0L);
		}
		Marshal.WriteInt32(properties, 0, bufferSize);
		Marshal.WriteInt32(properties, 40, 1);
		Marshal.WriteInt32(properties, 44, 131072);
		Marshal.WriteInt32(properties, 48, 64);
		Marshal.WriteInt32(properties, 52, 8);
		Marshal.WriteInt32(properties, 56, 32);
		Marshal.WriteInt32(properties, 64, 0x100 | (useMillisecondFlush ? 16 : 0));
		Marshal.WriteInt32(properties, 68, (!useMillisecondFlush) ? 1 : 100);
		Marshal.WriteInt32(properties, 116, 120);
		Marshal.WriteInt32(properties, 112, 2168);
		return properties;
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")]
	public static extern uint StartTraceW(out ulong sessionHandle, string sessionName, nint properties);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")]
	public static extern uint ControlTraceW(ulong sessionHandle, string? sessionName, nint properties, uint controlCode);

	[DllImport("advapi32.dll", EntryPoint = "EnableTraceEx2")]
	public static extern uint EnableTraceEx2(ulong sessionHandle, ref Guid providerId, uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword, uint timeoutMs, nint enableParameters);

	public static uint EnableProviderWithEventIdFilter(ulong sessionHandle, Guid providerId, byte level, ReadOnlySpan<ushort> eventIds, ulong matchAnyKeyword = 0uL)
	{
		int filterSize = 4 + 2 * eventIds.Length;
		nint eventFilter = Marshal.AllocHGlobal(filterSize);
		nint descriptor = Marshal.AllocHGlobal(Marshal.SizeOf<EventFilterDescriptor>());
		nint parameters = Marshal.AllocHGlobal(Marshal.SizeOf<EnableTraceParameters>());
		try
		{
			Marshal.WriteByte(eventFilter, 0, 1);
			Marshal.WriteByte(eventFilter, 1, 0);
			Marshal.WriteInt16(eventFilter, 2, (short)eventIds.Length);
			for (int index = 0; index < eventIds.Length; index++)
			{
				Marshal.WriteInt16(eventFilter, 4 + 2 * index, (short)eventIds[index]);
			}
			Marshal.StructureToPtr(new EventFilterDescriptor
			{
				DataPointer = (ulong)eventFilter,
				Size = (uint)filterSize,
				Type = 2147484160u
			}, descriptor, fDeleteOld: false);
			Marshal.StructureToPtr(new EnableTraceParameters
			{
				Version = 2u,
				EnableFilterDescriptor = descriptor,
				FilterDescriptorCount = 1u
			}, parameters, fDeleteOld: false);
			return EnableTraceEx2(sessionHandle, ref providerId, 1u, level, matchAnyKeyword, 0uL, 0u, parameters);
		}
		finally
		{
			Marshal.FreeHGlobal(parameters);
			Marshal.FreeHGlobal(descriptor);
			Marshal.FreeHGlobal(eventFilter);
		}
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenTraceW", SetLastError = true)]
	public static extern ulong OpenTraceW(ref EventTraceLogfile logFile);

	[DllImport("advapi32.dll", EntryPoint = "ProcessTrace")]
	public static extern uint ProcessTrace(ulong[] traceHandles, uint handleCount, nint startTime, nint endTime);

	[DllImport("advapi32.dll", EntryPoint = "CloseTrace")]
	public static extern uint CloseTrace(ulong traceHandle);
}
