namespace Glimbar.Core.Taskbar.Model;

public static class SearchShortcutKey
{
	private const uint _searchVirtualKey = 83u;

	public static bool IsSearchKey(uint keyCode)
	{
		return keyCode == _searchVirtualKey;
	}

	public static bool MatchesWindowsSearchShortcut(uint keyCode, bool windowsDown, bool shift, bool control, bool alt)
	{
		if ((IsSearchKey(keyCode) & windowsDown) && !shift && !control)
		{
			return !alt;
		}
		return false;
	}
}
