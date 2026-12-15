using System.Linq;
using System.Text;

namespace Glimbar.Core.Common;

public static class PackagedAppDisplayName
{
	public static string GetDisplayName(string packageFamilyName)
	{
		string? publisher = ExtractPublisherName(packageFamilyName);
		if (publisher == null)
		{
			return packageFamilyName;
		}
		return SplitPascalCase(publisher);
	}

	public static string GetDisplayNameForFamily(string displayName, string packageFamilyName)
	{
		if (!(ExtractPublisherName(packageFamilyName) == displayName))
		{
			return displayName;
		}
		return SplitPascalCase(displayName);
	}

	private static string? ExtractPublisherName(string packageFamilyName)
	{
		int appSeparator = packageFamilyName.IndexOf('!');
		int publisherSeparator = ((appSeparator > 0) ? packageFamilyName.LastIndexOf('_', appSeparator) : (-1));
		if (publisherSeparator <= 0)
		{
			return null;
		}
		return packageFamilyName.Substring(0, publisherSeparator).Split('.').LastOrDefault((string text) => text.Length > 0);
	}

	private static string SplitPascalCase(string name)
	{
		StringBuilder stringBuilder = new StringBuilder(name.Length + 4);
		for (int index = 0; index < name.Length; index++)
		{
			if (index > 0 && char.IsUpper(name[index]) && (char.IsLower(name[index - 1]) || (char.IsUpper(name[index - 1]) && index + 1 < name.Length && char.IsLower(name[index + 1]))))
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append(name[index]);
		}
		return stringBuilder.ToString();
	}
}
