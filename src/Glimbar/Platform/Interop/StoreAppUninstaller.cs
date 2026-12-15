using System;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.App;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Glimbar.Platform.Interop;

internal static class StoreAppUninstaller
{
	public static StoreApp? TryResolveUninstallableApp(string target)
	{
		string? packageFamilyName = ShellTargetValidator.TryGetPackageFamilyName(target);
		if (packageFamilyName == null)
		{
			return null;
		}
		if (string.Equals(packageFamilyName, WindowsPackageIdentity.PackageFamilyName, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		try
		{
			Package? package = new PackageManager().FindPackagesForUser("", packageFamilyName).FirstOrDefault((Package candidate) => !candidate.IsFramework && !candidate.IsResourcePackage);
			if (package is null || package.SignatureKind == PackageSignatureKind.System)
			{
				return null;
			}
			if (package.GetAppListEntries().Count != 1)
			{
				return null;
			}
			string? displayName = package.DisplayName?.Trim();
			return (string.IsNullOrEmpty(displayName) || displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) ? null : new StoreApp(displayName, package.Id.FullName);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Uninstall: Windows did not say what the app is: " + exception.Message);
			return null;
		}
	}

	public static async Task<bool> TryUninstallAsync(StoreApp app)
	{
		try
		{
			DeploymentResult deploymentResult = await new PackageManager().RemovePackageAsync(app.FullName).AsTask().ConfigureAwait(continueOnCapturedContext: false);
			if (deploymentResult?.ExtendedErrorCode is not { } exception)
			{
				AppLogger.Log("Uninstall: the Store app is gone");
				return true;
			}
			AppLogger.Log($"Uninstall: Windows would not remove the Store app: 0x{exception.HResult:X8} {deploymentResult.ErrorText}");
		}
		catch (Exception uninstallError)
		{
			AppLogger.Log($"Uninstall: Windows would not remove the Store app: 0x{uninstallError.HResult:X8} {uninstallError.Message}");
		}
		return false;
	}
}
