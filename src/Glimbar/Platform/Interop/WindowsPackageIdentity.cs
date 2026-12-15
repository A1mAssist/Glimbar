using System;
using Glimbar.App;
using Windows.ApplicationModel;

namespace Glimbar.Platform.Interop;

internal static class WindowsPackageIdentity
{
	public static string PackageFamilyName { get; private set; } = "";

	public static string PackageVersion { get; private set; } = "";

	public static bool IsStoreSigned { get; private set; }

	public static bool HasPackageDetails { get; private set; }

	public static bool IsPackaged { get; } = TryReadPackageIdentity();

	private static bool TryReadPackageIdentity()
	{
		Package current;
		try
		{
			current = Package.Current;
			PackageFamilyName = current.Id.FamilyName;
		}
		catch
		{
			return false;
		}
		try
		{
			PackageVersion version = current.Id.Version;
			PackageVersion = $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
			IsStoreSigned = current.SignatureKind == PackageSignatureKind.Store;
			HasPackageDetails = true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Package details unreadable: " + exception.Message);
		}
		return true;
	}
}
