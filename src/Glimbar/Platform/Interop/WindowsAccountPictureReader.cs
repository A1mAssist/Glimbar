using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace Glimbar.Platform.Interop;

internal static class WindowsAccountPictureReader
{
	public static string? GetCurrentUserPicturePath()
	{
		using WindowsIdentity identity = WindowsIdentity.GetCurrent();
		string? sid = identity.User?.Value;
		if (string.IsNullOrEmpty(sid))
			return null;

		using RegistryKey? accountPictures = Registry.LocalMachine.OpenSubKey(
			$@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}", writable: false);
		if (accountPictures is null)
			return null;

		foreach (string valueName in new[] { "Image192", "Image96", "Image448", "Image208", "Image240", "Image424", "Image64", "Image48", "Image40", "Image32", "Image1080" })
		{
			if (accountPictures.GetValue(valueName) is string path && File.Exists(path))
				return path;
		}
		return null;
	}
}
