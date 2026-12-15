using System;

namespace Glimbar.Core.Security;

public static class MinecraftWindowDetector
{
	public static bool IsMinecraftTitle(string? title)
	{
		if (title != null)
		{
			if (!title.Equals("javaw", StringComparison.OrdinalIgnoreCase))
			{
				return title.Equals("java", StringComparison.OrdinalIgnoreCase);
			}
			return true;
		}
		return false;
	}

	public static bool IsMinecraftClass(string? className, string? title)
	{
		return className is "GLFW30" or "LWJGL"
			|| title?.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase) == true;
	}
}
