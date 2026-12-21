using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Diagnostics;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class FpsCounterPermission : IDisposable
{
	public sealed record ProcessFamily
	{
		public int[] Roots { get; set; }

		public IReadOnlyList<int> Pids { get; set; }

		public ProcessFamily(int[] roots, IReadOnlyList<int> pids)
		{
			this.Roots = roots;
			this.Pids = pids;
		}

		public void Deconstruct(out int[] roots, out IReadOnlyList<int> pids)
		{
			roots = Roots;
			pids = Pids;
		}
	}

	private const string _traceSessionName = "Glimbar.Fps";

	private readonly GpuTraceSession.EventRecordCallback _traceCallback;

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private readonly FpsMonitor _monitor = new FpsMonitor(Stopwatch.Frequency);

	private ulong _traceHandle;

	private ulong _traceSessionId = ulong.MaxValue;

	private nint _traceProperties;

	private Thread? _traceThread;
	private bool _traceThreadAbandoned;

	private int _eventCount;

	private int _presentCount;

	private int _traceLogThrottle;

	private double _lastTraceLogSeconds;

	private (uint Dxgi, uint D3D9, uint Kernel) _providerGuids;

	private const double _traceLogInterval = 10.0;

	private static readonly object _permissionLock = new object();

	private static Task<bool>? _permissionTask;

	private static readonly SecurityIdentifier _performanceLogUsersSid = new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null);

	private const uint _invalidProcessId = uint.MaxValue;

	private const double _familyRefreshSeconds = 3.0;

	private const double _traceRetrySeconds = 5.0;

	private double _lastFamilyRefreshSeconds = double.NegativeInfinity;

	private int[] _processIds = Array.Empty<int>();

	private IReadOnlyList<int> _candidateProcessIds = Array.Empty<int>();

	private volatile ProcessFamily? _pendingFamily;

	private int _familyRefreshInProgress;

	private double _nextEnableAttemptSeconds;

	private bool _permissionLogged;

	private static readonly bool _traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_FPS_DEBUG") == "1";

	private double _lastFrameSeconds;

	private double _lastSecondSeconds;

	public FrameTimeGraph? FrameTimes => _monitor.LastFrameTimeGraph;

	public FpsState FpsState => _monitor.State;

	public float? GetSmoothedFps()
	{
		return (float?)_monitor.SmoothedFps;
	}

	public bool IsFrameTimeGraphEnabled()
	{
		return _monitor.FrameTimeGraphEnabled;
	}

	public void SetFrameTimeGraphEnabled(bool enabled)
	{
		_monitor.FrameTimeGraphEnabled = enabled;
	}

	public FpsCounterPermission()
	{
		_traceCallback = OnGpuEvent;
	}

	public static bool IsPerformanceLoggingUser()
	{
		try
		{
			using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
			WindowsPrincipal windowsPrincipal = new WindowsPrincipal(ntIdentity);
			return windowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator) || windowsPrincipal.IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null));
		}
		catch
		{
			return false;
		}
	}

	private static string GetPerformanceLogGroupName()
	{
		try
		{
			string value = ((NTAccount)_performanceLogUsersSid.Translate(typeof(NTAccount))).Value;
			int domainSeparatorIndex = value.LastIndexOf('\\');
			return (domainSeparatorIndex >= 0) ? value.Substring(domainSeparatorIndex + 1) : value;
		}
		catch (Exception exception)
		{
			AppLogger.Log("FPS group name not resolved, trying the English one: " + exception.Message);
			return "Performance Log Users";
		}
	}

	public static void StartPermissionCheck()
	{
		lock (_permissionLock)
		{
			if (_permissionTask == null)
			{
				_permissionTask = Task.Run((Func<bool>)CheckGroupMembership);
			}
		}
	}

	public static bool TryGetPermission()
	{
		StartPermissionCheck();
		Task<bool>? task;
		lock (_permissionLock)
		{
			task = _permissionTask;
		}
		return task is { IsCompletedSuccessfully: true } && task.Result;
	}

	public static bool CheckPermissionNow()
	{
		bool result = CheckGroupMembership();
		lock (_permissionLock)
		{
			_permissionTask = Task.FromResult(result);
			return result;
		}
	}

	private static bool CheckGroupMembership()
	{
		nint memberBuffer = 0;
		try
		{
			using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
			SecurityIdentifier? user = windowsIdentity.User;
			if (user is null)
			{
				return false;
			}
			uint queryStatus = NetLocalGroupGetMembers(null, GetPerformanceLogGroupName(), 0u, out memberBuffer, uint.MaxValue, out var membersRead, out var _, 0);
			if (queryStatus != 0)
			{
				AppLogger.Log($"FPS group check failed: NetLocalGroupGetMembers {queryStatus}");
				return false;
			}
			for (int index = 0; index < membersRead; index++)
			{
				nint memberSidPointer = Marshal.ReadIntPtr(memberBuffer, index * IntPtr.Size);
				if (memberSidPointer != 0 && new SecurityIdentifier(memberSidPointer) == user)
				{
					return true;
				}
			}
			return false;
		}
		catch (Exception exception)
		{
			AppLogger.Log("FPS group check failed: " + exception.Message);
			return false;
		}
		finally
		{
			if (memberBuffer != 0)
			{
				NetApiBufferFree(memberBuffer);
			}
		}
	}

	[DllImport("netapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "NetLocalGroupGetMembers")]
	private static extern uint NetLocalGroupGetMembers(string? server, string groupName, uint level, out nint buffer, uint preferredMaxLength, out uint entriesRead, out uint totalEntries, nint resumeHandle);

	[DllImport("netapi32.dll", EntryPoint = "NetApiBufferFree")]
	private static extern uint NetApiBufferFree(nint buffer);

	public static bool GrantPermission()
	{
		if (CheckPermissionNow())
		{
			return true;
		}
		try
		{
			string value;
			using (WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent())
			{
				value = windowsIdentity.Name.Replace("\"", "");
			}
			string text = GetPerformanceLogGroupName().Replace("\"", "");
			AppLogger.Log("FPS permission: adding the account to \"" + text + "\"");
			string fileName = "net.exe";
			using Process? process = Process.Start(new ProcessStartInfo(fileName, $"localgroup \"{text}\" \"{value}\" /add")
			{
				UseShellExecute = true,
				Verb = "runas",
				WindowStyle = ProcessWindowStyle.Hidden
			});
			process?.WaitForExit(30000);
		}
		catch (Exception exception)
		{
			AppLogger.Log("FPS permission not granted: " + exception.Message);
			return false;
		}
		return CheckPermissionNow();
	}

	public void UpdateTrackedProcesses(int foregroundPid, int secondPid, int thirdPid)
	{
		double totalSeconds = _clock.Elapsed.TotalSeconds;
		Span<int> rootBuffer = stackalloc int[3];
		int rootCount = 0;
		ReadOnlySpan<int> candidates = [foregroundPid, secondPid, thirdPid];
		foreach (int pid in candidates)
		{
			if (pid > 0 && pid != Environment.ProcessId && !rootBuffer[..rootCount].Contains(pid))
				rootBuffer[rootCount++] = pid;
		}
		rootBuffer = rootBuffer.Slice(0, rootCount);
		rootBuffer.Sort();
		bool rootsChanged = !((ReadOnlySpan<int>)rootBuffer).SequenceEqual((ReadOnlySpan<int>)_processIds);
		int[] roots = _processIds;
		if (rootsChanged)
		{
			_processIds = (roots = rootBuffer.ToArray());
			_candidateProcessIds = roots;
			_monitor.SetProcessIds(roots);
		}
		ProcessFamily? pendingFamily = Interlocked.Exchange(ref _pendingFamily, null);
		if (pendingFamily is not null && ((ReadOnlySpan<int>)pendingFamily.Roots.AsSpan()).SequenceEqual((ReadOnlySpan<int>)_processIds))
		{
			_candidateProcessIds = pendingFamily.Pids;
			_monitor.SetProcessIds(pendingFamily.Pids);
		}
		if (roots.Length == 0 || (!rootsChanged && totalSeconds - _lastFamilyRefreshSeconds < 3.0) || Interlocked.CompareExchange(ref _familyRefreshInProgress, 1, 0) != 0)
		{
			return;
		}
		_lastFamilyRefreshSeconds = totalSeconds;
		RefreshProcessFamily(roots);
	}

	// Keep the worker closure off the per-frame path between family scans.
	private void RefreshProcessFamily(int[] roots)
	{
		Task.Run(() =>
		{
			try
			{
				List<int> familyIds = new List<int>();
				foreach (int rootId in roots)
				{
					foreach (int processId in ProcessSnapshot.GetProcessAndDescendantIds(rootId))
					{
						if (!familyIds.Contains(processId))
						{
							familyIds.Add(processId);
						}
					}
				}
				_pendingFamily = new ProcessFamily(roots, familyIds);
			}
			catch (Exception exception)
			{
				AppLogger.Log("FPS process tree: " + exception.Message);
			}
			finally
			{
				Volatile.Write(ref _familyRefreshInProgress, 0);
			}
		});
	}

	public void EnsureTraceSession()
	{
		if (!_monitor.ShouldAttemptTraceStart())
		{
			return;
		}
		double totalSeconds = _clock.Elapsed.TotalSeconds;
		if (totalSeconds < _nextEnableAttemptSeconds)
		{
			return;
		}
		_nextEnableAttemptSeconds = totalSeconds + 5.0;
		if (!IsPerformanceLoggingUser())
		{
			if (!_permissionLogged)
			{
				_permissionLogged = true;
				AppLogger.Log($"FPS: this account is not in the \"{GetPerformanceLogGroupName()}\" group, so frame rates stay hidden; the Settings page explains how to grant it");
			}
			_monitor.RequirePermission();
			return;
		}
		_traceProperties = GpuTraceSession.AllocateTraceProperties();
		GpuTraceSession.ControlTraceW(0uL, "Glimbar.Fps", _traceProperties, 1u);
		Marshal.FreeHGlobal(_traceProperties);
		_traceProperties = GpuTraceSession.AllocateTraceProperties();
		uint traceStartStatus = GpuTraceSession.StartTraceW(out _traceHandle, "Glimbar.Fps", _traceProperties);
		if (traceStartStatus == 87)
		{
			AppLogger.Log("FPS trace: no millisecond flush here; handing frames over once a second");
			Marshal.FreeHGlobal(_traceProperties);
			_traceProperties = GpuTraceSession.AllocateTraceProperties(false);
			traceStartStatus = GpuTraceSession.StartTraceW(out _traceHandle, "Glimbar.Fps", _traceProperties);
		}
		if (traceStartStatus != 0)
		{
			AppLogger.Log($"FPS trace could not start: {traceStartStatus}");
			StopTrace(true);
			_monitor.SetPermissionState(traceStartStatus == 5);
			return;
		}
		_providerGuids = (Dxgi: EnableProvider(GpuCounterCatalog.DxgiProviderId, 42, 0uL), D3D9: EnableProvider(GpuCounterCatalog.D3D9ProviderId, 1, 0uL), Kernel: EnableProvider(GpuCounterCatalog.KernelProviderId, 184, 134217728uL));
		(uint, uint, uint) tuple = _providerGuids;
		if (tuple.Item1 != 0 || tuple.Item2 != 0 || tuple.Item3 != 0)
		{
			AppLogger.Log($"FPS trace: enabling the providers returned DXGI {_providerGuids.Dxgi}, D3D9 {_providerGuids.D3D9}, kernel {_providerGuids.Kernel}");
		}
		if (_providerGuids.Dxgi != 0 && _providerGuids.D3D9 != 0 && _providerGuids.Kernel != 0)
		{
			StopTrace(true);
			_monitor.SetPermissionState(_providerGuids.Dxgi == 5 || _providerGuids.D3D9 == 5 || _providerGuids.Kernel == 5);
			return;
		}
		nint sessionNamePtr = Marshal.StringToHGlobalUni("Glimbar.Fps");
		GpuTraceSession.EventTraceLogfile traceLog = new GpuTraceSession.EventTraceLogfile
		{
			LoggerName = sessionNamePtr,
			ProcessTraceMode = 268439808u,
			EventRecordCallback = Marshal.GetFunctionPointerForDelegate(_traceCallback)
		};
		_traceSessionId = GpuTraceSession.OpenTraceW(ref traceLog);
		Marshal.FreeHGlobal(sessionNamePtr);
		if (_traceSessionId == ulong.MaxValue)
		{
			AppLogger.Log($"FPS trace could not be opened: {Marshal.GetLastWin32Error()}");
			StopTrace(true);
			_monitor.SetPermissionState(false);
			return;
		}
		_lastTraceLogSeconds = _clock.Elapsed.TotalSeconds;
		_monitor.Start(Stopwatch.GetTimestamp());
		_nextEnableAttemptSeconds = 0.0;
		_eventCount = 0;
		_presentCount = 0;
		_traceLogThrottle = 0;
		ulong sessionId = _traceSessionId;
		_traceThreadAbandoned = false;
		_traceThread = new Thread(() =>
		{
			try
			{
				GpuTraceSession.ProcessTrace(new ulong[1] { sessionId }, 1u, 0, 0);
			}
			finally
			{
				// Keep this instance and its callback delegate alive as long as ProcessTrace can still call it.
				GC.KeepAlive(this);
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar FPS"
		};
		_traceThread.Start();
	}

	private uint EnableProvider(Guid providerGuid, ushort eventId, ulong keyword = 0uL)
	{
		ReadOnlySpan<ushort> buffer = new[] { eventId };
		uint filterStatus = GpuTraceSession.EnableProviderWithEventIdFilter(_traceHandle, providerGuid, 4, buffer, keyword);
		if (filterStatus == 0)
		{
			return filterStatus;
		}
		string keywordSuffix = keyword == 0 ? "" : $" under keyword 0x{keyword:X}";
		AppLogger.Log($"FPS trace: the event filter for {providerGuid} returned {filterStatus}; enabling the provider{keywordSuffix}");
		return GpuTraceSession.EnableTraceEx2(_traceHandle, ref providerGuid, 1u, 4, keyword, 0uL, 0u, 0);
	}

	private unsafe void OnGpuEvent(nint eventData)
	{
		Interlocked.Increment(ref _eventCount);
		int processId = Marshal.ReadInt32(eventData, 12);
		long timestamp = Marshal.ReadInt64(eventData, 16);
		ushort eventId = (ushort)Marshal.ReadInt16(eventData, 40);
		Guid providerId = *(Guid*)(eventData + 24);
		ulong swapchain = 0uL;
		bool has32BitHeader = ((ushort)Marshal.ReadInt16(eventData, 4) & 0x20) != 0;
		int pointerSize = (has32BitHeader ? 4 : 8);
		if ((ushort)Marshal.ReadInt16(eventData, 86) >= pointerSize)
		{
			nint userData = Marshal.ReadIntPtr(eventData, 96);
			if (userData != 0)
			{
				swapchain = (ulong)(has32BitHeader ? ((uint)Marshal.ReadInt32(userData)) : Marshal.ReadInt64(userData));
			}
		}
		if (GpuCounterCatalog.IsEngineCounter(providerId, eventId) || GpuCounterCatalog.IsMemoryCounter(providerId, eventId))
		{
			Interlocked.Increment(ref _presentCount);
		}
		_monitor.RecordGpuSample(processId, providerId, eventId, swapchain, timestamp);
	}

	private string FormatFpsReading(string format)
	{
		return _monitor.SmoothedFps is double fps
			? $"{fps.ToString(format)} from pid {_monitor.MeasuredProcessId}"
			: "none";
	}

	public void Tick()
	{
		double nowSeconds = _clock.Elapsed.TotalSeconds;
		_monitor.RecordFrame(Stopwatch.GetTimestamp());
		if (_monitor.State == FpsState.Running && nowSeconds - _lastTraceLogSeconds >= 10.0 && Interlocked.Exchange(ref _traceLogThrottle, 1) == 0)
		{
			int presentCount = Volatile.Read(in _presentCount);
			string traceMessage;
			if (presentCount != 0)
			{
				traceMessage = $"FPS trace: {presentCount} presents from all processes in {10.0:F0} s, candidates [{string.Join(",", _candidateProcessIds)}], reading {FormatFpsReading("F0")}";
			}
			else
			{
				traceMessage = $"FPS trace: no Present events in {10.0:F0} s with a game in front ({Volatile.Read(in _eventCount)} events of any kind; candidates [{string.Join(",", _candidateProcessIds)}]; providers enabled DXGI {_providerGuids.Dxgi}, D3D9 {_providerGuids.D3D9}, kernel {_providerGuids.Kernel})";
			}
			AppLogger.Log(traceMessage);
		}
		if (_traceEnabled)
		{
			if (_monitor.LastFrameRate is { } frameRate)
			{
				if (frameRate.Fps > 300.0 && nowSeconds - _lastSecondSeconds >= 1.0)
				{
					_lastSecondSeconds = nowSeconds;
					long[] frameTimes = _monitor.GetFrameTimes(frameRate, 2.0);
					AppLogger.Log($"FPS debug: {frameRate.Fps:F0} from pid {frameRate.Pid}, swapchain 0x{frameRate.Swapchain:X}: {frameTimes.Length} presents in {Stopwatch.GetElapsedTime(frameTimes[0], frameTimes[^1]).TotalMilliseconds:F0} ms, the newest {Stopwatch.GetElapsedTime(frameTimes[^1]).TotalMilliseconds:F0} ms ago");
				}
			}
		}
		if (_traceEnabled && nowSeconds - _lastFrameSeconds >= 1.0)
		{
			_lastFrameSeconds = nowSeconds;
			AppLogger.Log($"FPS debug: seen {_eventCount}, candidates [{string.Join(",", _candidateProcessIds)}], reading {FormatFpsReading("F1")}");
		}
	}

	public void Stop()
	{
		if (_monitor.State == FpsState.Running)
		{
			StopTrace(false);
		}
		_monitor.Stop();
		_nextEnableAttemptSeconds = 0.0;
	}

	private void StopTrace(bool waitForThread = true)
	{
		if (_traceSessionId != ulong.MaxValue)
		{
			GpuTraceSession.CloseTrace(_traceSessionId);
			_traceSessionId = ulong.MaxValue;
		}
		if (_traceHandle != 0L)
		{
			GpuTraceSession.ControlTraceW(_traceHandle, null, _traceProperties, 1u);
			_traceHandle = 0uL;
		}
		Thread? thread = _traceThread;
		_traceThread = null;
		if (waitForThread && thread is not null)
		{
			if (!thread.Join(2000))
				_traceThreadAbandoned = true;
		}
		else if (thread is not null)
		{
			_traceThreadAbandoned = true;
		}
		if (_traceProperties != 0 && !_traceThreadAbandoned)
		{
			Marshal.FreeHGlobal(_traceProperties);
			_traceProperties = 0;
		}
	}

	public void Dispose()
	{
		StopTrace(true);
		GC.KeepAlive(_traceCallback);
	}
}
