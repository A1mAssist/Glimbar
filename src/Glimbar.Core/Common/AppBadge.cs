using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using Glimbar.Core.Taskbar;

namespace Glimbar.Core.Common;

public record struct AppBadge(int Count, BadgeGlyph Glyph)
{
	public static readonly AppBadge Empty;

	public string Text
	{
		get
		{
			if (Count <= 99)
			{
				return Count.ToString(CultureInfo.InvariantCulture);
			}
			return "99+";
		}
	}

	public bool IsEmpty
	{
		get
		{
			if (Count <= 0)
			{
				return Glyph == BadgeGlyph.None;
			}
			return false;
		}
	}

	public static AppBadge Parse(string? xml)
	{
		if (string.IsNullOrWhiteSpace(xml))
		{
			return Empty;
		}
		try
		{
			XmlReaderSettings settings = new XmlReaderSettings
			{
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				IgnoreComments = true
			};
			using XmlReader xmlReader = XmlReader.Create(new StringReader(xml), settings);
			if (xmlReader.MoveToContent() != XmlNodeType.Element || xmlReader.LocalName != "badge")
			{
				return Empty;
			}
			string? badgeValue = xmlReader.GetAttribute("value")?.Trim();
			if (string.IsNullOrEmpty(badgeValue))
			{
				return Empty;
			}
			if (int.TryParse(badgeValue, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
			{
				return count > 0 ? new AppBadge(count, BadgeGlyph.None) : Empty;
			}
			return badgeValue.All(char.IsAsciiLetter) && Enum.TryParse<BadgeGlyph>(badgeValue, ignoreCase: true, out var glyph) && glyph != BadgeGlyph.None
				? new AppBadge(0, glyph)
				: Empty;
		}
		catch (XmlException)
		{
			return Empty;
		}
	}

	public static bool IsExpired(long fileTimeUtc, DateTime now)
	{
		if (fileTimeUtc > 0)
		{
			return fileTimeUtc < now.ToFileTimeUtc();
		}
		return false;
	}
}
