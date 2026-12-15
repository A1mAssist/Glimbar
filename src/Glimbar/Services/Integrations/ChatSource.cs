using Glimbar.Core.Integrations;

namespace Glimbar.Services.Integrations;

public record struct ChatSource(ChatPlatform Platform, string Channel, ChatStatus Status, string Detail = "")
{
	public static ChatSource CreateOff(ChatPlatform platform)
	{
		return new ChatSource(platform, "", ChatStatus.Off, "");
	}
}
