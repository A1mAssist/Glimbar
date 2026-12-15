using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal readonly record struct EverythingFileResult(string Path, string Name);

internal interface IEverythingFileSearchProvider
{
	IReadOnlyList<EverythingFileResult> Search(string query, int maxResults, CancellationToken cancellationToken);
}

internal sealed class EverythingFileSearchProvider : IEverythingFileSearchProvider
{
	public static readonly EverythingFileSearchProvider Instance = new();

	private const uint RequestFlags = EverythingRequestFileName | EverythingRequestPath;
	private const uint EverythingRequestFileName = 0x00000001;
	private const uint EverythingRequestPath = 0x00000002;
	private const uint SortNameAscending = 1;
	private const int PathBufferLength = 32768;
	private const int EverythingErrorIpc = 2;

	private static readonly Lock QueryGate = new();
	private static int _nativeState;
	private static int _lastReportedError;

	public IReadOnlyList<EverythingFileResult> Search(string query, int maxResults, CancellationToken cancellationToken)
	{
		if (!OperatingSystem.IsWindows() || maxResults <= 0 || string.IsNullOrWhiteSpace(query) || cancellationToken.IsCancellationRequested)
			return [];

		lock (QueryGate)
		{
			if (cancellationToken.IsCancellationRequested || !EnsureAvailable())
				return [];

			try
			{
				Everything_SetSearchW(query);
				Everything_SetMatchPath(0);
				Everything_SetMatchCase(0);
				Everything_SetMatchWholeWord(0);
				Everything_SetRegex(0);
				Everything_SetRequestFlags(RequestFlags);
				Everything_SetSort(SortNameAscending);
				Everything_SetOffset(0);
				Everything_SetMax((uint)maxResults);
				if (Everything_QueryW(1) == 0)
				{
					ReportQueryError(Everything_GetLastError());
					return [];
				}
				Volatile.Write(ref _lastReportedError, 0);

				uint count = Math.Min(Everything_GetNumResults(), (uint)maxResults);
				if (count == 0)
					return [];

				char[] buffer = ArrayPool<char>.Shared.Rent(PathBufferLength);
				try
				{
					var results = new List<EverythingFileResult>((int)count);
					var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					for (uint index = 0; index < count; index++)
					{
						if (cancellationToken.IsCancellationRequested)
							break;
						uint length = Everything_GetResultFullPathNameW(index, buffer, (uint)buffer.Length);
						if (length == 0 || length >= buffer.Length)
							continue;
						string path = new string(buffer, 0, (int)length);
						if (path.Length == 0 || !seen.Add(path))
							continue;
						string name = Path.GetFileName(path.TrimEnd('\\'));
						results.Add(new EverythingFileResult(path, name.Length > 0 ? name : path));
					}
					return results;
				}
				finally
				{
					ArrayPool<char>.Shared.Return(buffer);
				}
			}
			catch (Exception error) when (error is not OutOfMemoryException)
			{
				AppLogger.Log("Everything: file search failed: " + error.Message);
				return [];
			}
		}
	}

	private static bool EnsureAvailable()
	{
		if (_nativeState == 2)
			return false;
		if (_nativeState == 1)
			return true;
		try
		{
			_ = Everything_GetMajorVersion();
			_nativeState = 1;
			return true;
		}
		catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
		{
			_nativeState = 2;
			AppLogger.Log("Everything: native search library unavailable: " + error.Message);
			return false;
		}
	}

	private static void ReportQueryError(uint error)
	{
		if (error == (uint)Volatile.Read(ref _lastReportedError))
			return;
		Volatile.Write(ref _lastReportedError, (int)error);
		AppLogger.Log(error == EverythingErrorIpc
			? "Everything: the search client is not running; Start keeps recent files and Explorer search."
			: $"Everything: file search returned error {error}.");
	}

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetSearchW", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern void Everything_SetSearchW([MarshalAs(UnmanagedType.LPWStr)] string search);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetMatchPath", ExactSpelling = true)]
	private static extern void Everything_SetMatchPath(int enable);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetMatchCase", ExactSpelling = true)]
	private static extern void Everything_SetMatchCase(int enable);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetMatchWholeWord", ExactSpelling = true)]
	private static extern void Everything_SetMatchWholeWord(int enable);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetRegex", ExactSpelling = true)]
	private static extern void Everything_SetRegex(int enable);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetRequestFlags", ExactSpelling = true)]
	private static extern void Everything_SetRequestFlags(uint flags);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetSort", ExactSpelling = true)]
	private static extern void Everything_SetSort(uint sort);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetOffset", ExactSpelling = true)]
	private static extern void Everything_SetOffset(uint offset);

	[DllImport("Everything64.dll", EntryPoint = "Everything_SetMax", ExactSpelling = true)]
	private static extern void Everything_SetMax(uint maxResults);

	[DllImport("Everything64.dll", EntryPoint = "Everything_QueryW", ExactSpelling = true)]
	private static extern int Everything_QueryW(int wait);

	[DllImport("Everything64.dll", EntryPoint = "Everything_GetNumResults", ExactSpelling = true)]
	private static extern uint Everything_GetNumResults();

	[DllImport("Everything64.dll", EntryPoint = "Everything_GetResultFullPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint Everything_GetResultFullPathNameW(uint index, [Out] char[] buffer, uint bufferSize);

	[DllImport("Everything64.dll", EntryPoint = "Everything_GetLastError", ExactSpelling = true)]
	private static extern uint Everything_GetLastError();

	[DllImport("Everything64.dll", EntryPoint = "Everything_GetMajorVersion", ExactSpelling = true)]
	private static extern uint Everything_GetMajorVersion();
}
