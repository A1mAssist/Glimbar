using System.Threading;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void SyncVolumeKeyHook()
	{
		bool shouldHookVolumeKeys = _settings.ShowVolumeHud;
		if (shouldHookVolumeKeys != (_volumeKeyHook != null))
		{
			if (shouldHookVolumeKeys)
			{
				_volumeKeyHook = new VolumeKeyHook(HandleVolumeKey);
				return;
			}
			_volumeKeyHook?.Dispose();
			_volumeKeyHook = null;
		}
	}

	private void HandleVolumeKey(bool increase)
	{
		var volume = _audioOutputService.VolumeSnapshot;
		// At the endpoints the audio service may not raise a level change event.
		bool atLimit = increase ? volume.Level >= 0.995f && !volume.Muted : volume.Level <= 0.005f || volume.Muted;
		if (atLimit) PostToMainThread(ShowVolumeHud);
	}

	private void ShowVolumeHud()
	{
		if (_volumeFlyoutHider.IsProbing())
		{
			return;
		}
		if (_settings.ReplaceVolumeFlyout)
		{
			_volumeFlyoutHider.KeepFlyoutsHidden();
		}
		if (_settings.ShowVolumeHud && !HasOpenVolumeControl())
		{
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Volume: the pop-up is shown at {_audioOutputService.VolumeSnapshot.Level:P0}{(_audioOutputService.VolumeSnapshot.Muted ? ", muted" : "")}");
			}
			ShowHud(HudKind.Volume, _islandMetrics.HudSeconds, "");
		}
	}

	private bool IsVolumeHudActive(double nowSeconds)
	{
		if (Volatile.Read(ref _hudRequest)?.Kind == HudKind.Volume)
			return true;
		if (_hudKind != HudKind.Volume)
			return false;
		if (_hudVisibleUntil > nowSeconds)
			return true;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.PanelController.HudProgress > 0.001f)
				return true;
		}
		return false;
	}

	private bool HasOpenControlsPanel()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (IsControlsPanelOpen(window))
				return true;
		}
		return false;
	}

	private bool HasOpenVolumeControl()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (IsControlsPanelOpen(window) || IsMediaPanelOpen(window))
				return true;
		}
		return false;
	}

	private bool HasOpenMediaPanel()
	{
		foreach (IslandWindow window in _islandWindows)
		{
			if (IsMediaPanelOpen(window))
				return true;
		}
		return false;
	}

	private static bool IsControlsPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Controls;

	private static bool IsMediaPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Media;
}
