using Glimbar.Core.Agents;
using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AgentNotificationAppsTests
{
	[Theory]
	[InlineData("OpenAI.Codex_2p2nqsd0c76g0!App", "OpenAI.Codex_2p2nqsd0c76g0", "", AgentKind.Codex)]
	[InlineData("OpenAI.ChatGPT_abc!App", "OpenAI.ChatGPT_abc", "", AgentKind.Codex)]
	[InlineData("SomeApp", "", @"C:\Program Files\OpenAI\ChatGPT.exe", AgentKind.Codex)]
	[InlineData("Claude_abc!App", "Claude_abc", "", AgentKind.Claude)]
	[InlineData("SomeApp", "", @"C:\Users\me\AppData\Local\AnthropicClaude\claude.exe", AgentKind.Claude)]
	[InlineData("Claude", "", "", AgentKind.Claude)]
	public void DesktopAgentToastsMapToTheirAgent(string aumid, string family, string program, AgentKind expected)
	{
		Assert.Equal(expected, AgentNotificationApps.Classify(aumid, family, program));
	}

	[Theory]
	[InlineData("QQ", "", "")]
	[InlineData("Spotify.desktop.client", "", @"C:\Users\me\AppData\Roaming\Spotify\Spotify.exe")]
	[InlineData("", "", "")]
	public void OtherNotificationsStayUntagged(string aumid, string family, string program)
	{
		Assert.Null(AgentNotificationApps.Classify(aumid, family, program));
	}
}
