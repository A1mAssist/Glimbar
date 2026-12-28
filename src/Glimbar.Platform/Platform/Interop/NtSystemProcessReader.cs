using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.Core.Diagnostics;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal sealed class NtSystemProcessReader : IDisposable
{
	private const int SystemProcessInformation = 5;
	private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
	private const int InitialBufferBytes = 512 * 1024;
	private const int MaximumBufferBytes = 32 * 1024 * 1024;
	private const uint ProcessQueryLimitedInformation = 0x1000;
	private const int CreateTimeOffset = 32;
	private const int UserTimeOffset = 40;
	private const int KernelTimeOffset = 48;
	private const int WorkingSetPrivateOffset = 8;
	private const int ProcessIdOffset = 80;
	private const int WorkingSetSizeOffset = 144;

	private readonly record struct CpuIdentity(long CpuTicks, long CreateTime);

	private nint _buffer;
	private int _capacity;
	private int _length;
	private Dictionary<int, CpuIdentity> _previous = new();
	private Dictionary<int, CpuIdentity> _next = new();
	private readonly List<ProcessUsageReading> _samples = new();
	private long _lastSampleTimestamp;
	private bool _disposed;

	internal void ResetBaseline() => _lastSampleTimestamp = 0;

	public IReadOnlyList<ProcessUsageReading> ReadTop(int count = ProcessUsageRanker.DefaultTopCount)
	{
		if (_disposed || count <= 0 || !TryQuery())
			return Array.Empty<ProcessUsageReading>();

		long now = Stopwatch.GetTimestamp();
		double elapsedSeconds = _lastSampleTimestamp == 0
			? 0.0 : Stopwatch.GetElapsedTime(_lastSampleTimestamp, now).TotalSeconds;
		_lastSampleTimestamp = now;

		_next.Clear();
		_samples.Clear();
		int offset = 0;
		int entries = 0;
		while (offset >= 0 && offset + ProcessIdOffset + 4 <= _length && entries++ < 8192)
		{
			nint entry = _buffer + offset;
			int nextOffset = Marshal.ReadInt32(entry);
			long createTime = Marshal.ReadInt64(entry, CreateTimeOffset);
			long userTime = Marshal.ReadInt64(entry, UserTimeOffset);
			long kernelTime = Marshal.ReadInt64(entry, KernelTimeOffset);
			long cpuTicks = Math.Max(0L, userTime) + Math.Max(0L, kernelTime);
			long workingSetPrivate = Marshal.ReadInt64(entry, WorkingSetPrivateOffset);
			int processId = Marshal.ReadInt32(entry, ProcessIdOffset);
			if (processId > 0)
			{
				long workingSet = workingSetPrivate > 0
					? workingSetPrivate : Math.Max(0L, Marshal.ReadInt64(entry, WorkingSetSizeOffset));
				long delta = 0;
				if (_previous.TryGetValue(processId, out CpuIdentity previous) && previous.CreateTime == createTime && elapsedSeconds > 0.0)
					delta = Math.Max(0L, cpuTicks - previous.CpuTicks);
				_next[processId] = new CpuIdentity(cpuTicks, createTime);
				_samples.Add(new ProcessUsageReading(
					processId,
					"",
					ProcessUsageRanker.CpuPercent(delta, elapsedSeconds, Environment.ProcessorCount),
					workingSet));
			}
			if (nextOffset <= 0)
				break;
			offset += nextOffset;
		}
		(_previous, _next) = (_next, _previous);
		// The first pass establishes CPU deltas; ranking zeroes would select by RAM instead.
		if (elapsedSeconds <= 0.0) return Array.Empty<ProcessUsageReading>();
		IReadOnlyList<ProcessUsageReading> selected = ProcessUsageRanker.SelectTop(_samples, count);
		if (selected.Count == 0)
			return selected;
		var named = new ProcessUsageReading[selected.Count];
		for (int index = 0; index < selected.Count; index++)
		{
			ProcessUsageReading reading = selected[index];
			named[index] = reading with { Name = ResolveName(reading.ProcessId) };
		}
		return named;
	}

	private bool TryQuery()
	{
		if (_buffer == 0)
		{
			_capacity = InitialBufferBytes;
			_buffer = Marshal.AllocHGlobal(_capacity);
		}
		for (int attempt = 0; attempt < 5; attempt++)
		{
			int status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _capacity, out int required);
			if (status == 0)
			{
				_length = required > 0 && required <= _capacity ? required : _capacity;
				return true;
			}
			if (status != StatusInfoLengthMismatch || required <= _capacity || required > MaximumBufferBytes)
				return false;
			_capacity = Math.Min(MaximumBufferBytes, Math.Max(required, _capacity * 2));
			_buffer = Marshal.ReAllocHGlobal(_buffer, _capacity);
		}
		return false;
	}

	private static string ResolveName(int processId)
	{
		if (processId == 4)
			return "System";
		nint process = Win32NativeApi.OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
		if (process != 0)
		{
			try
			{
				char[] path = new char[1024];
				uint length = (uint)path.Length;
				if (Win32NativeApi.QueryFullProcessImageName(process, 0, path, ref length) && length > 0)
				{
					string name = Path.GetFileNameWithoutExtension(new string(path, 0, (int)length));
					if (name.Length > 0)
						return name;
				}
			}
			finally
			{
				Win32NativeApi.CloseHandle(process);
			}
		}
		try
		{
			using Process fallback = Process.GetProcessById(processId);
			return string.IsNullOrWhiteSpace(fallback.ProcessName) ? $"PID {processId}" : fallback.ProcessName;
		}
		catch
		{
			return $"PID {processId}";
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		if (_buffer != 0)
		{
			Marshal.FreeHGlobal(_buffer);
			_buffer = 0;
		}
		_previous.Clear();
		_next.Clear();
	}

	[DllImport("ntdll.dll", EntryPoint = "NtQuerySystemInformation")]
	private static extern int NtQuerySystemInformation(int informationClass, nint buffer, int bufferLength, out int returnLength);
}
