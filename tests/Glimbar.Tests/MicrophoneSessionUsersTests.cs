using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class MicrophoneSessionUsersTests
{
	[Theory]
	[InlineData("Discord", "discord", "DiscordPTB", "DISCORDCANARY")]
	[InlineData("Teams", "ms-teams", "TEAMS")]
	[InlineData("Zoom", "zoom", "CptHost")]
	[InlineData("WhatsApp", "whatsapp.root", "WhatsApp")]
	[InlineData("Telegram", "telegram")]
	[InlineData("Skype", "skype")]
	[InlineData("Slack", "slack")]
	[InlineData("Signal", "signal")]
	[InlineData("your browser", "Chrome", "msedge", "opera", "brave", "firefox", "vivaldi")]
	[InlineData("Discorddevelopment", "discorddevelopment")]
	[InlineData("CHroMe.exe", "cHroMe.exe")]
	[InlineData("", "")]
	public void LabelsComeFromTheProcessNameAndPreserveUnknownSuffixes(string label, params string[] processes)
	{
		foreach (string process in processes)
		{
			var users = new MicrophoneSessionUsers();
			users.Add("sample_package", process);
			Assert.Equal((true, true, label), users.GetActivity([]));
		}
	}

	[Fact]
	public void IgnoredAndSystemProcessesRemainVisibleInThePrivacyList()
	{
		var users = new MicrophoneSessionUsers();
		Assert.Equal((false, false, ""), users.GetActivity([]));
		users.Add(@"C:\sample\ignored.exe", "Discord");
		Assert.Equal((false, false, ""), users.GetActivity(["IGNORED"]));
		users.Add("svchost.exe", "svchost");
		Assert.Equal((true, false, ""), users.GetActivity(["ignored"]));
		users.Add("app_package", "cpthost");
		Assert.Equal((true, true, "Zoom"), users.GetActivity(["ignored"]));
		Assert.Equal((true, true, "Discord"), users.GetActivity([]));
		Assert.Equal([@"C:\sample\ignored.exe", "svchost.exe", "app_package"], users.Ids);
	}

	[Fact]
	public void DuplicateProcessesKeepFirstIdentityAndMatchingLabelAcrossCaptureDevices()
	{
		var users = new MicrophoneSessionUsers();
		users.Add("dir#App.EXE", "Zoom");
		users.Add("path/app", "Slack");
		users.Add("other", "chrome");
		Assert.Equal(["dir#App.EXE", "other"], users.Ids);
		Assert.Equal((true, true, "Zoom"), users.GetActivity([]));
		Assert.Equal((true, true, "your browser"), users.GetActivity(["app.exe"]));
	}

	[Fact]
	public void EmptyProcessIdentityIsKeptOnceAndStillCountsAsAnActiveSession()
	{
		var users = new MicrophoneSessionUsers();
		users.Add("", "");
		users.Add("", "Zoom");
		Assert.Equal("", Assert.Single(users.Ids));
		Assert.Equal((true, true, ""), users.GetActivity([""]));
	}

	[Fact]
	public void BackgroundAudioNamesUseExactCaseInsensitiveProcessNames()
	{
		string[] excluded = [
			"OBS64", "obs32", "Audacity", "streamlabs obs", "xsplit.core", "vmix64", "medal", "sharex",
			"nvidia broadcast", "nvidia rtx voice", "voicemeeter", "voicemeeter_x64", "voicemeeterpro",
			"voicemeeterpro_x64", "voicemeeter8", "voicemeeter8x64", "wavelink", "elgato wave link",
			"sonarstudio", "steelseriessonar", "krisp", "gamebar", "gamebarftserver"
		];
		Assert.All(excluded, process => Assert.True(MicrophoneSessionUsers.IsBackgroundAudioProcess(process)));
		Assert.False(MicrophoneSessionUsers.IsBackgroundAudioProcess("obs64.exe"));
		Assert.False(MicrophoneSessionUsers.IsBackgroundAudioProcess("gamebarhelper"));
		Assert.False(MicrophoneSessionUsers.IsBackgroundAudioProcess(""));
	}
}
