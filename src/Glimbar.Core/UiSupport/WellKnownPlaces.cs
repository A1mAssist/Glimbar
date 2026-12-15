using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class WellKnownPlaces
{
	public sealed record WellKnownPlacesValue
	{
		public string Windows { get; set; }

		public string App { get; set; }

		public string UserProfile { get; set; }

		public WellKnownPlacesValue(string windows, string app, string userProfile)
		{
			this.Windows = windows;
			this.App = app;
			this.UserProfile = userProfile;

		}

		public void Deconstruct(out string windows, out string app, out string userProfile)
		{
			windows = Windows;
			app = App;
			userProfile = UserProfile;
		}
	}

	private static readonly string[] _excludedPathFragments = new string[5]
	{
		"\\Microsoft\\EdgeWebView\\",
		"\\Microsoft\\Edge\\",
		"\\WindowsApps\\Microsoft.",
		"\\dotnet\\shared\\",
		"\\Windows Defender\\"
	};

	public static IReadOnlyList<string> BuildQuickLinks(IEnumerable<string> paths, WellKnownPlacesValue places)
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string>();
		foreach (string item in paths)
		{
			if (!string.IsNullOrWhiteSpace(item) && !IsUnderKnownPlace(item, places) && hashSet.Add(item))
			{
				string text = Path.GetDirectoryName(item) ?? "";
				if (places.UserProfile.Length > 0 && text.StartsWith(places.UserProfile, StringComparison.OrdinalIgnoreCase))
				{
					text = "%USERPROFILE%" + text.Substring(places.UserProfile.Length);
				}
				list.Add(Path.GetFileName(item) + " (" + text + ")");
			}
		}
		return list;
	}

	private static bool IsUnderKnownPlace(string path, WellKnownPlacesValue places)
	{
		if (!IsUnderDirectory(path, places.Windows) && !IsUnderDirectory(path, places.App))
		{
			return _excludedPathFragments.Any((string value) => path.Contains(value, StringComparison.OrdinalIgnoreCase));
		}
		return true;
	}

	private static bool IsUnderDirectory(string path, string directory)
	{
		if (directory.Length > 0)
		{
			return path.StartsWith(directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}
}
