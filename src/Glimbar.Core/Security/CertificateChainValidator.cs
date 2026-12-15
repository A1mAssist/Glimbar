using System;
using System.Formats.Asn1;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Glimbar.Core.Security;

public static class CertificateChainValidator
{
	private static readonly byte[] _magicHeader = "PKCX"u8.ToArray();

	private static readonly byte[] _trustBlockMarker = "AXBM"u8.ToArray();

	private static readonly string[] _trustedThumbprints = new string[3]
	{
		"EB9204785126C26ADADCBBD44FE2B0C642A71078",
		"8F43288AD272F3103B6FB1428485EA3014C0BCFE",
		"3B1EFD3A66EA28B16697394703A72CA340A05BD5"
	};

	private const int _maxChainDepth = 6;

	public static bool HasMagicHeader(ReadOnlySpan<byte> data)
	{
		return data.Length > _magicHeader.Length && data.StartsWith(_magicHeader);
	}

	public static ReadOnlySpan<byte> StripMagicHeader(ReadOnlySpan<byte> data)
	{
		return HasMagicHeader(data) ? data[_magicHeader.Length..] : default;
	}

	public static bool IsTrustedThumbprint(string thumbprint)
	{
		return thumbprint.Length > 0 && _trustedThumbprints.Contains(thumbprint, StringComparer.OrdinalIgnoreCase);
	}

	public static byte[]? ExtractTrustBlockHash(ReadOnlySpan<byte> data)
	{
		int markerIndex = data.IndexOf(_trustBlockMarker);
		if (markerIndex < 0)
		{
			return null;
		}
		int start = markerIndex + _trustBlockMarker.Length;
		return data.Length - start >= SHA256.HashSizeInBytes
			? data.Slice(start, SHA256.HashSizeInBytes).ToArray()
			: null;
	}

	public static bool VerifyTrustBlock(ReadOnlySpan<byte> data, ReadOnlySpan<byte> content)
	{
		byte[]? expected = ExtractTrustBlockHash(data);
		return expected is not null && CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(content));
	}

	public static bool IsChainTrusted(X509Certificate2 leaf, X509Certificate2Collection chain)
	{
		X509Certificate2 current = leaf;
		for (int depth = 0; depth < _maxChainDepth; depth++)
		{
			X509Certificate2? issuer = FindIssuer(current, chain);
			if (issuer is null)
			{
				return false;
			}
			if (IsTrustedThumbprint(issuer.Thumbprint))
			{
				return true;
			}
			current = issuer;
		}
		return false;
	}

	private static X509Certificate2? FindIssuer(X509Certificate2 certificate, X509Certificate2Collection chain)
	{
		for (int index = 0; index < chain.Count; index++)
		{
			X509Certificate2 candidate = chain[index];
			if (candidate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData)
				&& IsCertificateAuthority(candidate)
				&& VerifySignature(certificate, candidate))
			{
				return candidate;
			}
		}
		return null;
	}

	private static bool IsCertificateAuthority(X509Certificate2 certificate)
	{
		foreach (X509Extension extension in certificate.Extensions)
		{
			if (extension is X509BasicConstraintsExtension constraints)
			{
				return constraints.CertificateAuthority;
			}
		}
		return false;
	}

	private static bool VerifySignature(X509Certificate2 certificate, X509Certificate2 issuer)
	{
		try
		{
			AsnReader asnReader = new AsnReader(certificate.RawData, AsnEncodingRules.DER).ReadSequence();
			ReadOnlyMemory<byte> readOnlyMemory = asnReader.ReadEncodedValue();
			string text = asnReader.ReadSequence().ReadObjectIdentifier();
			byte[] array = asnReader.ReadBitString(out var _);
			HashAlgorithmName? hashAlgorithmName;
			if (!(text == "1.2.840.113549.1.1.11") && !(text == "1.2.840.10045.4.3.2"))
			{
				if (!(text == "1.2.840.113549.1.1.12") && !(text == "1.2.840.10045.4.3.3"))
				{
					hashAlgorithmName = ((!(text == "1.2.840.113549.1.1.13") && !(text == "1.2.840.10045.4.3.4")) ? ((HashAlgorithmName?)null) : new HashAlgorithmName?(HashAlgorithmName.SHA512));
				}
				else
				{
					hashAlgorithmName = HashAlgorithmName.SHA384;
				}
			}
			else
			{
				hashAlgorithmName = HashAlgorithmName.SHA256;
			}
			HashAlgorithmName? hashAlgorithmName2 = hashAlgorithmName;
			if (!hashAlgorithmName2.HasValue)
			{
				return false;
			}
			if (text.StartsWith("1.2.840.113549.", StringComparison.Ordinal))
			{
				using (RSA? rSA = issuer.GetRSAPublicKey())
				{
					return rSA?.VerifyData(readOnlyMemory.Span, array, hashAlgorithmName2.Value, RSASignaturePadding.Pkcs1) ?? false;
				}
			}
			using ECDsa? eCDsa = issuer.GetECDsaPublicKey();
			return eCDsa?.VerifyData(readOnlyMemory.Span, array, hashAlgorithmName2.Value, DSASignatureFormat.Rfc3279DerSequence) ?? false;
		}
		catch (Exception exception) when (exception is AsnContentException || exception is CryptographicException || exception is ArgumentException)
		{
			return false;
		}
	}
}
