using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public sealed record StartFolder
{
	public string Name { get; set; }

	public IReadOnlyList<string> Apps { get; set; }

	private const string _folderSchemePrefix = "folder:";

	private const char _entrySeparator = '|';

	public StartFolder(string name, IReadOnlyList<string> apps)
	{
		this.Name = name;
		this.Apps = apps;

	}

	public static bool HasFolderPrefix(string entry)
	{
		return entry.StartsWith("folder:", StringComparison.Ordinal);
	}

	public static StartFolder? ParseEntry(string entry)
	{
		if (!HasFolderPrefix(entry))
		{
			return null;
		}
		string[] parts = entry.Substring("folder:".Length).Split('|');
		string[] apps = (from path in parts.Skip(1)
						 where path.Length > 0
						 select path).ToArray();
		if (apps.Length != 0)
		{
			return new StartFolder(parts[0], apps);
		}
		return null;
	}

	public string EncodeEntry()
	{
		return "folder:" + SanitizeName(Name) + "|" + string.Join('|', Apps);
	}

	public static string SanitizeName(string name)
	{
		return name.Replace('|', ' ').Trim();
	}

	public void Deconstruct(out string name, out IReadOnlyList<string> apps)
	{
		name = Name;
		apps = Apps;
	}
}
