using System;

namespace Glimbar.Core.Clipboard;

public static class ColumnCountClamp
{
	public const int MinNotificationSeconds = 2;

	public const int MaxNotificationSeconds = 15;

	public const int DefaultNotificationSeconds = 5;

	public static int ClampNotificationSeconds(int seconds)
	{
		return Math.Clamp(seconds, 2, 15);
	}
}
