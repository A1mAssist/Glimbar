using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TrayRecoveryTests
{
	private const string SpotifyPath = @"C:\Users\A1mAssist\AppData\Roaming\Spotify\Spotify.exe";

	[Fact]
	public void SpotifyHistoryIsReusableWhenRunningWithoutLiveIcon()
	{
		TrayRecord record = new(SpotifyPath, Guid.Empty, 0, "Spotify", [1, 2, 3]);
		TrayRecoverySelection selection = TrayIconExtractor.SelectMissingTrayIcons(
			[record],
			Array.Empty<TrayLiveIcon>(),
			processName => processName.Equals("Spotify", StringComparison.OrdinalIgnoreCase)
				? [new TrayProcessImage(49116, SpotifyPath)]
				: Array.Empty<TrayProcessImage>(),
			path => path ?? "",
			key => key == record.Key ? new TrayClick(0xE000, 4) : null);

		TrayRecoveryCandidate candidate = Assert.Single(selection.Candidates);
		Assert.Equal(SpotifyPath, candidate.ExecutablePath);
		Assert.Equal([49116], candidate.ProcessIds);
		Assert.Equal(0xE000u, candidate.Click.Message);
		Assert.Empty(selection.Rejections);
	}

	[Fact]
	public void SpotifyHistoryIsRejectedWhenExecutableAlreadyHasLiveIcon()
	{
		TrayRecord record = new(SpotifyPath, Guid.Empty, 0, "Spotify", [1, 2, 3]);
		TrayLiveIcon live = new(0x1234, 0, Guid.Empty, SpotifyPath, 49116) { ExecutablePath = SpotifyPath };
		TrayRecoverySelection selection = TrayIconExtractor.SelectMissingTrayIcons(
			[record],
			[live],
			_ => [new TrayProcessImage(49116, SpotifyPath)],
			path => path ?? "",
			_ => new TrayClick(0xE000, 4));

		Assert.Empty(selection.Candidates);
		TrayRecoveryRejection rejection = Assert.Single(selection.Rejections);
		Assert.Equal(TrayRecoverySkipReason.AlreadyLive, rejection.Reason);
	}

	[Fact]
	public void FallbackChoosesTheChromiumTrayWindowInsteadOfTheGpuProcessWindow()
	{
		TrayRecoveryWindow[] windows =
		[
			new(0x100, 100, "Chrome_WidgetWin_1", true),
			new(0x101, 200, "Chrome_WidgetWin_0", false),
			new(0x102, 100, "Chrome_WidgetWin_0", false),
			new(0x103, 100, "Chrome_WidgetWin_0", true)
		];

		Assert.Equal(0x102, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows));
	}

	[Fact]
	public void FallbackDoesNotGuessBetweenOrdinaryWindows()
	{
		TrayRecoveryWindow[] windows =
		[
			new(0x200, 100, "MainWindow", true),
			new(0x201, 100, "HiddenWindow", false)
		];

		Assert.Equal(0, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows));
	}
}
