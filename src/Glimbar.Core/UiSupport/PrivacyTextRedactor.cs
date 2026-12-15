using System;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.UiSupport;

public static class PrivacyTextRedactor
{
	public static string Redact(string text)
	{
		ArgumentNullException.ThrowIfNull(text, "line");
		string redactedText = text;
		if (redactedText.Contains("Users", StringComparison.OrdinalIgnoreCase))
		{
			redactedText = WindowsUserProfilePathRegex.GetRegex().Replace(redactedText, "${before}(user)");
		}
		if (redactedText.Contains("/s/", StringComparison.Ordinal))
		{
			redactedText = ShortLinkPathRegex.GetRegex().Replace(redactedText, "/s/…");
		}
		if (redactedText.Contains('.'))
		{
			redactedText = SpecialIpv4AddressRegex.GetRegex().Replace(redactedText, "${kind}.x.x");
		}
		if (redactedText.Contains(':'))
		{
			redactedText = Ipv6AddressRegex.GetRegex().Replace(redactedText, "(address)");
		}
		if (redactedText.Contains('@'))
		{
			redactedText = EmailAddressRegex.GetRegex().Replace(redactedText, "(mail address)");
		}
		return redactedText;
	}
}
