using System;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;

namespace Glimbar.Core.Clipboard;

public record struct NoticeLaunchTarget(NoticeLaunchKind Kind, string AppUserModelId, string Target = "")
{
	public const int MaxLaunchPathLength = 129;

	public const string WindowsAumidPrefix = "Windows.";

	private const string _defenderSettingsAumid = "Windows.Defender.SecurityCenter";

	private const string _defenderSettingsUri = "windowsdefender:";

	public static readonly NoticeLaunchTarget None = new NoticeLaunchTarget(NoticeLaunchKind.None, "", "");

	private static readonly char[] _invalidPathChars = new char[8] { '/', ':', '"', '<', '>', '|', '*', '?' };

	public bool CanOpen => Kind != NoticeLaunchKind.None;

	public string ShellPath
	{
		get
		{
			switch (Kind)
			{
				case NoticeLaunchKind.None:
					return "";
				case NoticeLaunchKind.Link:
				case NoticeLaunchKind.Program:
					return Target;
				default:
					return "shell:AppsFolder\\" + AppUserModelId;
			}
		}
	}

	public static NoticeLaunchTarget Resolve(string? appUserModelId, string? packageFamilyName = null, string? programPath = null)
	{
		string appId = (appUserModelId ?? "").Trim();
		if (appId.Equals(_defenderSettingsAumid, StringComparison.OrdinalIgnoreCase))
		{
			return new NoticeLaunchTarget(NoticeLaunchKind.Link, appId, _defenderSettingsUri);
		}
		if (AumidParser.ParseNotifyIconId(appId) != null)
		{
			if (programPath is null || !AumidParser.IsExistingExecutable(programPath))
			{
				return None;
			}
			return new NoticeLaunchTarget(NoticeLaunchKind.Program, appId, programPath);
		}
		if (appId.Contains('/') && AumidParser.TryParseAppUserModelId(appId, out Guid _, out string executableName) && executableName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			appId = appId.Substring(0, appId.IndexOf('}') + 1) + "\\" + executableName;
		}
		if (!IsValidLaunchPath(appId))
		{
			return None;
		}
		string packageFamily = (packageFamilyName ?? "").Trim();
		int separator = appId.IndexOf('!');
		return new NoticeLaunchTarget((packageFamily.Length > 0 || (separator > 0 && separator < appId.Length - 1 && appId.Substring(0, separator).Contains('_') && !appId.Contains('\\'))) ? NoticeLaunchKind.Packaged : NoticeLaunchKind.Desktop, appId, "");
	}

	private static bool IsValidLaunchPath(string path)
	{
		if (path.Length == 0 || path.Length > MaxLaunchPathLength)
		{
			return false;
		}
		if (path.StartsWith(WindowsAumidPrefix, StringComparison.OrdinalIgnoreCase) && !path.Contains('!'))
		{
			return false;
		}
		if (path.IndexOfAny(_invalidPathChars) >= 0 || path.Contains("..", StringComparison.Ordinal))
		{
			return false;
		}
		if (path[0] != '\\')
		{
			if (path[path.Length - 1] != '\\')
			{
				for (int index = 0; index < path.Length; index++)
				{
					if (char.IsControl(path[index]))
					{
						return false;
					}
				}
				return true;
			}
		}
		return false;
	}
}
