using System;

namespace Glimbar.Core.Taskbar;
public static class TrayCardPolicy
{
	public const int LeaveDelayMs = 550;
	public static int Left(int center, int width, int left, int right) => Math.Clamp(center - width / 2, left, Math.Max(left, right - width));
	public static bool Highlight(int count, bool initialized, bool highlighted, long newest, long lastSeen, bool open) => count > 0 && !open && (highlighted || (initialized && newest > lastSeen));
}
