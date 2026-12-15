using System;
using System.Linq;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TickStallRescue(double nowSeconds)
	{
		int attempts = IslandWindow.DeviceRecoveryAttempts;
		if (!IslandWindow.HasUnexpectedDeviceError)
		{
			if (_lastStallCount != 0)
			{
				_stallRescuePolicy.ClearStall();
			}
			_lastStallCount = 0;
		}
		else
		{
			if (attempts == _lastStallCount)
			{
				return;
			}
			_lastStallCount = attempts;
			bool fullscreen = _islandWindows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame || islandWindow.CurrentOcclusion == Occlusion.Fullscreen);
			switch (_stallRescuePolicy.NextStep(nowSeconds, D3D12CompositionRenderer.IsSoftwareRenderingForced() || IslandWindow.CompositionRenderer.UsesSoftwareAdapter, fullscreen))
			{
				case RescueStep.Processor:
					{
						D3D12CompositionRenderer.SetSoftwareRenderingForced(true);
						AppLogger.Log($"Island rescue: the graphics card has refused to let it draw for {_stallRescuePolicy.ElapsedSeconds(nowSeconds):0} s; the processor draws for the rest of this run");
						break;
					}
				case RescueStep.Restart:
					{
						AppLogger.Log($"Island rescue: refused for {_stallRescuePolicy.ElapsedSeconds(nowSeconds):0} s, by the processor's drawing too; Glimbar starts itself again (time {RestartHandoffService.RestartCount + 1} of {StallRescuePolicy.MaximumRescueAttempts})");
						AppLogger.Flush();
						if (RestartHandoffService.TryStartReplacementInstance())
						{
							RequestShutdown("it started itself again to bring the island back (island rescue)");
						}
						break;
					}
			}
		}
	}

	private bool IsWallpaperActionPlay()
	{
		return _lastWallpaperAction == WallpaperAction.Play;
	}

	private void HookGraphicsDeviceStall()
	{
		int renderThreadId = Environment.CurrentManagedThreadId;
		D3D12GraphicsDevice.BeforeDeviceCreation = () =>
		{
			if (Environment.CurrentManagedThreadId == renderThreadId && _hoverRepeatGate.TryConsumeRepeat(_uptimeStopwatch.Elapsed.TotalSeconds, IsWallpaperActionPlay()))
			{
				TrimMemoryAndLog("before a new graphics device is made");
			}
		};
	}

	private void CheckStallAndMemory(double nowSeconds)
	{
		if (_hoverRepeatGate.HasQueuedRepeat && D3D12GraphicsDevice.HasCurrentDevicePresented() && _hoverRepeatGate.CompleteRepeat(IsWallpaperActionPlay()))
		{
			TrimMemoryAndLog("the new graphics device has drawn");
		}
		LogMemoryFootprint(nowSeconds);
	}

	private void TrimMemoryAndLog(string reason)
	{
		long beforeBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
		TrimWorkingSet();
		AppLogger.Log($"Memory: the screens changed, {reason}: {BytesToMegabytes(beforeBytes):0} MB, {BytesToMegabytes(ProcessMemoryReader.GetPrivateWorkingSetBytes()):0} MB after handing back");
	}

	private void LogMemoryFootprint(double nowSeconds)
	{
		if (_footprintLogThrottle.ShouldLog(nowSeconds))
		{
			double megabytes = BytesToMegabytes(ProcessMemoryReader.GetPrivateWorkingSetBytes());
			if (_footprintLogThrottle.ShouldLogSpike(nowSeconds, megabytes))
			{
				AppLogger.Log($"Memory: {megabytes:0} MB, over {180.0:0} ({BytesToMegabytes(System.GC.GetTotalMemory(forceFullCollection: false)):0} MB of it Glimbar's own data); {_islandWindows.Count} island(s), {GetTaskbarOverlays().Count} taskbar(s), {_settings.DesktopWidgets.Count} widget(s), live wallpaper {_lastWallpaperAction}, {WindowCaptureService.GetActiveSessionCount()} window(s) behind the glass, quiet for {Math.Max(0.0, nowSeconds - _lastInteractionAt):0} s");
			}
		}
	}

	private static double BytesToMegabytes(long bytes)
	{
		return (double)bytes / 1048576.0;
	}
}
