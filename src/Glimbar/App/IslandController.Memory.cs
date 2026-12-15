using System;
using System.Threading;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const double MemorySweepIntervalSeconds = 600;
	private const double IdleTrimIntervalSeconds = 120;
	private const long MemoryGrowthThresholdBytes = 16 * 1024 * 1024;

	private void TickMemoryMaintenance(bool userActive)
	{
		double nowSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (IsCardWarmUpActive(nowSeconds))
			return;

		double quietSeconds = nowSeconds - _lastInteractionAt;
		bool startupSweep = _hudDurationSeconds < MemorySweepIntervalSeconds;
		bool settingsSweep = _settingsCleanupPending && !userActive && quietSeconds >= 5;
		if (_settingsCleanupPending && userActive && !_loggedCleanupDeferral && quietSeconds >= 5)
		{
			_loggedCleanupDeferral = true;
			TrimWorkingSet();
			if (TraceRenderLoop)
				AppLogger.Log("Memory: Settings let go with the pointer near; its pages handed back, the sweep waits");
		}

		if (!settingsSweep && (nowSeconds < _hudDurationSeconds || (!startupSweep && quietSeconds < IdleTrimIntervalSeconds)))
		{
			if (quietSeconds >= IdleTrimIntervalSeconds && nowSeconds >= _nextIdleTrimAt)
			{
				_nextIdleTrimAt = nowSeconds + IdleTrimIntervalSeconds;
				TrimWorkingSet();
				if (TraceRenderLoop)
					AppLogger.Log($"Memory: handed back, quiet {quietSeconds:0} s");
			}
			else if (TraceRenderLoop && _settingsCleanupPending && nowSeconds - _lastCleanupDiagnosticAt >= 10)
			{
				_lastCleanupDiagnosticAt = nowSeconds;
				AppLogger.Log($"Memory: the Settings sweep waits (near {userActive}, quiet {quietSeconds:0} s)");
			}
			return;
		}

		if (TraceRenderLoop)
		{
			string reason = settingsSweep ? "Settings let go" : startupSweep ? "startup" : "every ten minutes";
			AppLogger.Log($"Memory: swept ({reason}), quiet {quietSeconds:0} s");
		}
		CollectGarbageNow(nowSeconds);
		_cardWarmUpWindowReady = true;
	}

	private void TrimWorkingSet()
	{
		Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
		_cardWarmUpWindowReady = true;
	}

	private void CollectGarbageNow(double nowSeconds)
	{
		_nextIdleTrimAt = nowSeconds + IdleTrimIntervalSeconds;
		_settingsCleanupPending = false;
		_loggedCleanupDeferral = false;
		_hudDurationSeconds = nowSeconds + MemorySweepIntervalSeconds;
		GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
		Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
	}

	private bool LogMemoryGrowth(string context)
	{
		if (!TrackMemoryGrowth)
			return false;

		long currentBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
		long previousBytes = Interlocked.Exchange(ref _lastProcessMemoryBytes, currentBytes);
		long growthBytes = currentBytes - previousBytes;
		if (previousBytes <= 0 || growthBytes <= MemoryGrowthThresholdBytes)
			return false;

		AppLogger.Log($"mem jump: +{BytesToMegabytes(growthBytes):0} MB by {context} (now {BytesToMegabytes(currentBytes):0} MB)");
		return true;
	}
}
