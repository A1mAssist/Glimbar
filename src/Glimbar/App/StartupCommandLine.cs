using System;

namespace Glimbar.App;

internal enum StartupCommandKind
{
	ConsoleInput,
	NightLightHelper,
	WriteDump,
	TaskbarGuard,
	WallpaperCheck,
	StartMenuCheck,
	Tile,
	Untile,
	OpenShelf,
	Notify
}

internal readonly record struct StartupCommand(StartupCommandKind Kind, string[] Arguments);

internal static class StartupCommandLine
{
	internal static bool TryParseCommand(string[] arguments, out StartupCommand command)
	{
		command = default;
		if (arguments.Length == 0)
		{
			return false;
		}

		// Only switches sent to the notify endpoint ignore case.
		const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
		StartupCommandKind? kind = (arguments[0], arguments.Length) switch
		{
			("--console-input", _) => StartupCommandKind.ConsoleInput,
			("--nightlight-helper", _) => StartupCommandKind.NightLightHelper,
			("--write-dump", >= 5) => StartupCommandKind.WriteDump,
			("--taskbar-guard", >= 2) => StartupCommandKind.TaskbarGuard,
			("--wallpaper-check", >= 3) => StartupCommandKind.WallpaperCheck,
			("--start-menu-check", >= 4) => StartupCommandKind.StartMenuCheck,
			(var name, >= 4) when string.Equals(name, "--tile", ignoreCase) => StartupCommandKind.Tile,
			(var name, 2) when string.Equals(name, "--untile", ignoreCase) => StartupCommandKind.Untile,
			(var name, 2) when string.Equals(name, "--shelf", ignoreCase) => StartupCommandKind.OpenShelf,
			(var name, >= 2) when string.Equals(name, "--notify", ignoreCase) => StartupCommandKind.Notify,
			_ => null
		};

		if (kind is null)
		{
			return false;
		}

		command = new StartupCommand(kind.Value, arguments);
		return true;
	}

	internal static string? GetDemoMode(string[] arguments)
	{
		if (arguments.Length > 0 &&
			arguments[0].StartsWith("--demo-", StringComparison.OrdinalIgnoreCase))
		{
			return arguments[0].Substring("--demo-".Length);
		}

		return null;
	}

	internal static bool HasSettingsArgument(string[] arguments)
	{
		foreach (string argument in arguments)
		{
			if (string.Equals(argument, "--settings", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	internal static bool ShouldActivateExistingInstance(string[] arguments)
	{
		return arguments.Length == 0 || (arguments.Length == 1 && HasSettingsArgument(arguments));
	}
}
