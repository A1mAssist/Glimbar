using System;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool _screenshotSessionActive;
	private string _screenshotSessionDescription = "";

	private void RefreshScreenshotSession(bool force = false)
	{
		bool active = ScreenshotSessionDetector.TryGetActive(force, out string description);
		if (active == _screenshotSessionActive)
		{
			return;
		}
		_screenshotSessionActive = active;
		if (active)
		{
			_screenshotSessionDescription = description;
			AppLogger.Log($"Screenshot session: {description}; holding the island closed");
		}
		else
		{
			AppLogger.Log($"Screenshot session: ended ({_screenshotSessionDescription}); waiting for the pointer to leave");
			_screenshotSessionDescription = "";
		}
		foreach (IslandWindow window in _islandWindows)
		{
			window.SetScreenshotSessionActive(active);
		}
	}
}
