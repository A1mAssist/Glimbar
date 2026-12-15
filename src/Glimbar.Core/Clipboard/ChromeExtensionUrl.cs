using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Clipboard;

public static class ChromeExtensionUrl
{
	public static string? ExtractExtensionId(string urlOrId)
	{
		if (string.IsNullOrWhiteSpace(urlOrId))
		{
			return null;
		}
		Match match = HexLikeTokenRegex.GetRegex().Match(urlOrId.Trim());
		if (!match.Success)
		{
			return null;
		}
		return match.Value;
	}

	public static string BuildCrxDownloadUrl(string extensionId, string chromeVersion = "131.0.0.0")
	{
		return $"https://clients2.google.com/service/update2/crx?response=redirect&prodversion={chromeVersion}&acceptformat=crx2,crx3&x=id%3D{extensionId}%26uc";
	}
}
