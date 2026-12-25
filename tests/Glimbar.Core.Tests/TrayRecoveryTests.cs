using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TrayRecoveryTests
{
	private const string SpotifyPath = @"C:\Users\A1mAssist\AppData\Roaming\Spotify\Spotify.exe";

	[Fact]
	public void SameNameIsNotProofOfTheExecutableOrOfACallback()
	{
		var record = new TrayRecord(SpotifyPath, Guid.NewGuid(), 3, "Music", [1]);
		TrayProcessImage other = new(80, @"D:\Another\Spotify.exe");
		TrayProcessImage expected = new(81, SpotifyPath.ToUpperInvariant());
		TrayRecoverySelection Resolve(TrayProcessImage[] processes, TrayClick click, TrayLiveIcon[] live) =>
			TrayIconExtractor.SelectMissingTrayIcons([record], live, _ => processes, path => path ?? "", _ => click);
		var valid = new TrayClick(0x8001, 4);
		Assert.Equal(TrayRecoverySkipReason.NotRunning, Assert.Single(Resolve([other], valid, []).Rejections).Reason);
		Assert.Equal(TrayRecoverySkipReason.NoClickBehavior,
			Assert.Single(Resolve([expected], new TrayClick(0, 4), []).Rejections).Reason);
		var unrelated = new TrayLiveIcon(0x100, 3, Guid.NewGuid(), other.ExecutablePath, other.ProcessId);
		var candidate = Assert.Single(Resolve([expected, other], valid, [unrelated]).Candidates);
		Assert.Equal([81], candidate.ProcessIds);
		Assert.Equal(record.Id, candidate.Record.Id);
	}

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
			new(0x100, 100, "Chrome_WidgetWin_1", "Spotify", true),
			new(0x101, 200, "Chrome_WidgetWin_0", "", false),
			new(0x102, 100, "Chrome_WidgetWin_0", "", false),
			new(0x103, 100, "Chrome_WidgetWin_0", "", true)
		];

		Assert.Equal(0x100, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows));
	}

	[Fact]
	public void FallbackDoesNotGuessBetweenMultipleChromiumMainWindows()
	{
		TrayRecoveryWindow[] windows =
		[
			new(0x100, 100, "Chrome_WidgetWin_1", "QQ", true),
			new(0x101, 100, "Chrome_WidgetWin_1", "QQ", true),
			new(0x102, 100, "Chrome_WidgetWin_0", "", false)
		];

		Assert.Equal(0, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows));
	}

	[Fact]
	public void RememberedWindowWinsWhileItStillBelongsToTheRunningApp()
	{
		TrayRecoveryWindow[] windows =
		[
			new(0x100, 100, "Chrome_WidgetWin_1", "QQ", true),
			new(0x101, 100, "Chrome_WidgetWin_1", "QQ", true),
			new(0x103, 100, "Chrome_WidgetWin_0", "", false)
		];

		Assert.Equal(0x103, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows, 0x103));
		Assert.Equal(0, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows, 0x999));
	}

	[Fact]
	public void FallbackDoesNotGuessBetweenOrdinaryWindows()
	{
		TrayRecoveryWindow[] windows =
		[
			new(0x200, 100, "MainWindow", "Main", true),
			new(0x201, 100, "HiddenWindow", "", false)
		];

		Assert.Equal(0, TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows));
	}

	[Fact]
	public void ClickSettingsRememberTheOwnerWindowAndReadOldFiles()
	{
		Dictionary<string, TrayClick> oldSettings = TrayIconCache.ParseClickSettings(["file:spotify.exe|0|57344|3"]);
		TrayClick oldClick = Assert.Single(oldSettings).Value;
		Assert.Equal(new TrayClick(57344, 3), oldClick);

		Dictionary<string, TrayClick> settings = new()
		{
			["file:spotify.exe|0"] = new TrayClick(57344, 3, 0x160932)
		};
		IReadOnlyList<string> lines = TrayIconCache.SerializeClickSettings(settings);
		TrayClick roundTripped = Assert.Single(TrayIconCache.ParseClickSettings(lines)).Value;
		Assert.Equal(new TrayClick(57344, 3, 0x160932), roundTripped);
	}
}
