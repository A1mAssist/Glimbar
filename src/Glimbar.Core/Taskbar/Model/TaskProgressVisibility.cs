namespace Glimbar.Core.Taskbar.Model;

public static class TaskProgressVisibility
{
	public const int AllScreens = 0;

	public const int PrimaryOrOwnScreen = 1;

	public const int OwnScreenOnly = 2;

	public static bool ShouldShowOnScreen(int mode, bool primary, bool onOwnScreen) =>
		mode switch
		{
			PrimaryOrOwnScreen => primary || onOwnScreen,
			OwnScreenOnly => onOwnScreen,
			_ => true,
		};
}
