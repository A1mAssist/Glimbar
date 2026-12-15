using System;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Glimbar.Core.Deck.Protocol;

public static class DeckCertificateFactory
{
	private static readonly TimeSpan _certificateLifetime = TimeSpan.FromDays(825);

	private static readonly TimeSpan _renewalWindow = TimeSpan.FromDays(30);

	public static byte[] CreatePfxForAddress(IPAddress address, string hostName, DateTimeOffset now)
	{
		using ECDsa eCDsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		return CreatePfxWithKey(eCDsa, address, hostName, now);
	}

	public static byte[] CreatePfxFromCertificate(X509Certificate2 certificate, IPAddress address, string hostName, DateTimeOffset now)
	{
		ECParameters parameters;
		try
		{
			using ECDsa? eCDsa = certificate.GetECDsaPrivateKey();
			if (eCDsa == null)
			{
				return CreatePfxForAddress(address, hostName, now);
			}
			parameters = eCDsa.ExportParameters(includePrivateParameters: true);
		}
		catch (CryptographicException)
		{
			return CreatePfxForAddress(address, hostName, now);
		}
		using ECDsa eCDsa2 = ECDsa.Create(parameters);
		CryptographicOperations.ZeroMemory(parameters.D);
		return CreatePfxWithKey(eCDsa2, address, hostName, now);
	}

	private static byte[] CreatePfxWithKey(ECDsa key, IPAddress address, string hostName, DateTimeOffset now)
	{
		string displayName = new string(hostName.Where(character =>
			char.IsAsciiLetterOrDigit(character) || character is ' ' or '-').ToArray());
		CertificateRequest certificateRequest = new CertificateRequest(("CN=Glimbar PC Deck " + displayName).Trim(), key, HashAlgorithmName.SHA256);
		SubjectAlternativeNameBuilder subjectAlternativeNameBuilder = new SubjectAlternativeNameBuilder();
		subjectAlternativeNameBuilder.AddIpAddress(address);
		certificateRequest.CertificateExtensions.Add(subjectAlternativeNameBuilder.Build());
		certificateRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, 0, critical: true));
		certificateRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
		certificateRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection
		{
			new Oid("1.3.6.1.5.5.7.3.1")
		}, critical: false));
		using X509Certificate2 x509Certificate = certificateRequest.CreateSelfSigned(now.AddDays(-1.0), now + _certificateLifetime);
		return x509Certificate.Export(X509ContentType.Pfx);
	}

	public static X509Certificate2 LoadPfx(byte[] pfxData)
	{
		return X509CertificateLoader.LoadPkcs12(pfxData, null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
	}

	public static bool IsValidFor(X509Certificate2 certificate, IPAddress address, DateTimeOffset now)
	{
		if (now + _renewalWindow >= certificate.NotAfter)
		{
			return false;
		}
		foreach (X509SubjectAlternativeNameExtension item in certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>())
		{
			if (item.EnumerateIPAddresses().Contains(address))
			{
				return true;
			}
		}
		return false;
	}
}
