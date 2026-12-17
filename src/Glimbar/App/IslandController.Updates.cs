using System;
using System.Threading.Tasks;
using Glimbar.Scene;
using Glimbar.Services.Updates;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void StartAutomaticUpdateCheck()
	{
		if (!GlimbarUpdateService.IsManagedCopy) return;
		RunAfterDelay(30000, () => _ = CheckForUpdatesInBackgroundAsync());
	}

	private async Task CheckForUpdatesInBackgroundAsync()
	{
		try
		{
			var update = await GlimbarUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
			if (update is null) return;
			string version = update.TargetFullRelease.Version.ToString();
			PostToMainThread(() => ShowNotification(
				GlimbarLocalization.Translate("Glimbar update available"),
				GlimbarLocalization.TranslateFormat("Version {0} is ready. Open Settings to download it.", version),
				() => OpenSettingsSection("About", "Updates"),
				8f,
				NoticeGlyph.Download));
		}
		catch (Exception exception)
		{
			AppLogger.Log("Update check: " + exception.Message);
		}
	}
}
