using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Glimbar.Platform.Interop;

internal sealed class DeviceFileChannel : IDisposable
{
	private readonly FileStream _stream;

	private readonly int _reportLength;

	private const uint GenericRead = 2147483648u;

	private const uint GenericWrite = 1073741824u;

	private const uint ShareRead = 1u;

	private const uint ShareWrite = 2u;

	private const uint OpenExisting = 3u;

	private const uint Overlapped = 1073741824u;

	private DeviceFileChannel(FileStream stream, int reportLength)
	{
		_stream = stream;
		_reportLength = reportLength;
	}

	public static DeviceFileChannel? TryOpen(string devicePath, int reportLength)
	{
		SafeFileHandle safeFileHandle = CreateFileW(devicePath, GenericRead | GenericWrite, ShareRead | ShareWrite,
			0, OpenExisting, Overlapped, 0);
		if (safeFileHandle.IsInvalid)
		{
			safeFileHandle.Dispose();
			return null;
		}
		return new DeviceFileChannel(new FileStream(safeFileHandle, FileAccess.ReadWrite, 0, isAsync: true), reportLength);
	}

	public byte[]? SendAndWaitForReport(byte[] request, Func<byte[], bool> matchesReport, int timeoutMs)
	{
		using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(timeoutMs);
		try
		{
			_stream.WriteAsync(request, cancellationTokenSource.Token).AsTask().GetAwaiter()
				.GetResult();
			byte[] report = new byte[_reportLength];
			while (_stream.ReadAsync(report, cancellationTokenSource.Token).AsTask().GetAwaiter()
				.GetResult() <= 0 || !matchesReport(report))
			{
			}
			return report;
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		catch (IOException)
		{
			return null;
		}
	}

	public byte[]? ReadReport(int timeoutMs)
	{
		using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(timeoutMs);
		try
		{
			byte[] report = new byte[_reportLength];
			return (_stream.ReadAsync(report, cancellationTokenSource.Token).AsTask().GetAwaiter()
				.GetResult() > 0) ? report : null;
		}
		catch (OperationCanceledException)
		{
			return null;
		}
		catch (IOException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		_stream.Dispose();
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);
}
