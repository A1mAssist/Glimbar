using System;
using System.Threading;
using Windows.ApplicationModel;

namespace Glimbar.Platform.Interop;

internal sealed class PackageChangeMonitor : IDisposable
{
	private readonly PackageCatalog? _catalog;

	private readonly Action<bool> _onPackageChange;

	private int _changeHandled;

	public PackageChangeMonitor(Action<bool> onPackageChange)
	{
		_onPackageChange = onPackageChange;
		if (!WindowsPackageIdentity.IsPackaged)
		{
			return;
		}
		try
		{
			_catalog = PackageCatalog.OpenForCurrentPackage();
			_catalog.PackageUninstalling += OnUninstalling;
			_catalog.PackageUpdating += OnUpdating;
		}
		catch (Exception exception)
		{
			_catalog = null;
			PlatformLog.Log("Package changes cannot be listened for: " + exception.Message);
		}
	}

	private void OnUninstalling(PackageCatalog sender, PackageUninstallingEventArgs args)
	{
		NotifyPackageChange(GetFamilyName(args.Package), args.IsComplete, args.Progress, true);
	}

	private void OnUpdating(PackageCatalog sender, PackageUpdatingEventArgs args)
	{
		NotifyPackageChange(GetFamilyName(args.SourcePackage), args.IsComplete, args.Progress, false);
	}

	private void NotifyPackageChange(string packageFamilyName, bool isComplete, double progress, bool isUninstalling)
	{
		if (!isComplete && string.Equals(packageFamilyName, WindowsPackageIdentity.PackageFamilyName, StringComparison.OrdinalIgnoreCase) && Interlocked.Exchange(ref _changeHandled, 1) == 0)
		{
			PlatformLog.Log($"Windows is {(isUninstalling ? "removing" : "updating")} Glimbar ({progress:0} %): Windows' taskbar is put back before it ends Glimbar");
			try
			{
				_onPackageChange(isUninstalling);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Package change: " + exception.Message);
			}
			PlatformLog.Flush();
		}
	}

	private static string GetFamilyName(Package? package)
	{
		try
		{
			return package?.Id.FamilyName ?? "";
		}
		catch (Exception)
		{
			return "";
		}
	}

	public void Dispose()
	{
		if (_catalog is not null)
		{
			_catalog.PackageUninstalling -= OnUninstalling;
			_catalog.PackageUpdating -= OnUpdating;
		}
	}
}
