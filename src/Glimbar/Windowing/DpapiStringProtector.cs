using System;
using System.Security.Cryptography;
using System.Text;

namespace Glimbar.Windowing;

internal static class DpapiStringProtector
{
	private const string Prefix = "dpapi:";

	public static string Protect(string plainText)
	{
		if (string.IsNullOrEmpty(plainText))
		{
			return "";
		}
		byte[] inArray = ProtectedData.Protect(Encoding.UTF8.GetBytes(plainText), null, DataProtectionScope.CurrentUser);
		return Prefix + Convert.ToBase64String(inArray);
	}

	public static string Unprotect(string protectedText)
	{
		if (string.IsNullOrEmpty(protectedText) || !protectedText.StartsWith(Prefix, StringComparison.Ordinal))
		{
			return "";
		}
		try
		{
			byte[] encryptedData = Convert.FromBase64String(protectedText[Prefix.Length..]);
			return Encoding.UTF8.GetString(ProtectedData.Unprotect(encryptedData, null, DataProtectionScope.CurrentUser));
		}
		catch (Exception exception) when (exception is CryptographicException or FormatException)
		{
			return "";
		}
	}
}
