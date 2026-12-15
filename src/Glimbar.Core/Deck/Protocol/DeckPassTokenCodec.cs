using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Glimbar.Core.Deck.Protocol;

public static class DeckPassTokenCodec
{
	public const int TokenVersion = 1;

	public const string SignaturePrefix = "glimbar-deck-cert:";

	public static readonly DateTimeOffset FreeAccessEndsAt = new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero);

	public static string CreateSigningKey(X509Certificate certificate)
	{
		return Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
	}

	public static ECDsa CreateIdentityKey()
	{
		return ECDsa.Create(ECCurve.NamedCurves.nistP256);
	}

	public static string ExportPublicKey(ECDsa key)
	{
		return EncodeBase64Url(key.ExportSubjectPublicKeyInfo());
	}

	public static string SignPayload(ECDsa key, string payload)
	{
		return EncodeBase64Url(key.SignData(Encoding.UTF8.GetBytes(SignaturePrefix + payload), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
	}

	public static bool TryParseToken([NotNullWhen(true)] string? token, out DeckPassInfo info)
	{
		info = default;
		if (string.IsNullOrEmpty(token))
		{
			return false;
		}
		int separator = token.IndexOf('.');
		if (separator <= 0 || separator != token.LastIndexOf('.') || separator == token.Length - 1)
		{
			return false;
		}
		if (!TryDecodeBase64Url(token.AsSpan(0, separator), out byte[] bytes))
		{
			return false;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(bytes);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.ValueKind != JsonValueKind.Object)
			{
				return false;
			}
			if (!rootElement.TryGetProperty("v", out var value) || value.ValueKind != JsonValueKind.Number || value.GetInt32() != 1)
			{
				return false;
			}
			if (!rootElement.TryGetProperty("key", out var keyNode) || keyNode.ValueKind != JsonValueKind.String)
			{
				return false;
			}
			if (!rootElement.TryGetProperty("kind", out var kindNode) || kindNode.ValueKind != JsonValueKind.String)
			{
				return false;
			}
			if (!rootElement.TryGetProperty("iat", out var value4) || !value4.TryGetInt64(out var value5))
			{
				return false;
			}
			if (!rootElement.TryGetProperty("exp", out var value6) || !value6.TryGetInt64(out var value7))
			{
				return false;
			}
			if (keyNode.GetString() is not string key || kindNode.GetString() is not string kind)
				return false;

			info = new DeckPassInfo(key, kind, DateTimeOffset.FromUnixTimeSeconds(value5), DateTimeOffset.FromUnixTimeSeconds(value7));
			return true;
		}
		catch (Exception exception) when (exception is JsonException || exception is FormatException || exception is ArgumentOutOfRangeException || exception is InvalidOperationException)
		{
			return false;
		}
	}

	public static bool VerifyTokenSignature(string? pass, ReadOnlySpan<byte> publicKey, out DeckPassInfo info)
	{
		if (!TryParseToken(pass, out info))
		{
			return false;
		}
		int separator = pass.IndexOf('.');
		if (!TryDecodeBase64Url(pass.AsSpan(separator + 1), out byte[] bytes))
		{
			return false;
		}
		try
		{
			using ECDsa eCDsa = ECDsa.Create();
			eCDsa.ImportSubjectPublicKeyInfo(publicKey, out var _);
			return eCDsa.VerifyData(Encoding.ASCII.GetBytes(pass.Substring(0, separator)), bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
		}
		catch (CryptographicException)
		{
			return false;
		}
	}

	public static bool VerifyBindingSignature(DeckPassInfo info, string? bind, string payload)
	{
		if (string.IsNullOrEmpty(bind) || !TryDecodeBase64Url((ReadOnlySpan<char>)info.Key, out byte[] bytes) || !TryDecodeBase64Url((ReadOnlySpan<char>)bind, out byte[] bytes2))
		{
			return false;
		}
		try
		{
			using ECDsa eCDsa = ECDsa.Create();
			eCDsa.ImportSubjectPublicKeyInfo(bytes, out var _);
			return eCDsa.VerifyData(Encoding.UTF8.GetBytes(SignaturePrefix + payload), bytes2, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
		}
		catch (CryptographicException)
		{
			return false;
		}
	}

	public static string EncodeBase64Url(ReadOnlySpan<byte> bytes)
	{
		return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-')
			.Replace('/', '_');
	}

	public static bool TryDecodeBase64Url(ReadOnlySpan<char> text, out byte[] bytes)
	{
		bytes = Array.Empty<byte>();
		if (text.IsEmpty || text.Length > 4096)
		{
			return false;
		}
		foreach (char character in text)
		{
			if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
			{
				return false;
			}
		}
		string encodedText = text.ToString().Replace('-', '+').Replace('_', '/');
		string paddedText = encodedText;
		encodedText = paddedText + (paddedText.Length % 4) switch
		{
			2 => "==",
			3 => "=",
			0 => "",
			_ => "!",
		};
		try
		{
			bytes = Convert.FromBase64String(encodedText);
			return true;
		}
		catch (FormatException)
		{
			return false;
		}
	}
}
