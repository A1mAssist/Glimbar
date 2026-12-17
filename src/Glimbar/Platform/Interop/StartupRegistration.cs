using System;
using System.IO;
using System.Threading.Tasks;
using Glimbar.App;
using Microsoft.Win32;
using Velopack.Locators;
using Windows.ApplicationModel;

namespace Glimbar.Platform.Interop;

internal readonly record struct StartupChangeResult(bool Succeeded, bool? Enabled);

internal static class StartupRegistration
{
	private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string RunValueName = "Glimbar";

	private const string StartupTaskId = "GlimbarStartup";

	private static volatile int _cachedState = -1;

	private static string GetExecutablePath()
	{
		return Environment.ProcessPath ?? "";
	}

	private static bool IsCurrentInstall()
	{
		try
		{
			IVelopackLocator locator = VelopackLocator.Current;
			if (locator.IsPortable || string.IsNullOrEmpty(locator.AppContentDir)) return false;
			string contentDirectory = Path.GetFullPath(locator.AppContentDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
			return Path.GetFullPath(GetExecutablePath()).StartsWith(contentDirectory, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private static bool IsCurrentPortable()
	{
		try
		{
			return VelopackLocator.Current.IsPortable;
		}
		catch
		{
			return false;
		}
	}

	public static void RepairStartupPath()
	{
		if (WindowsPackageIdentity.IsPackaged)
		{
			return;
		}
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
			if (registryKey?.GetValue(RunValueName) is string { Length: not 0 } runCommand)
			{
				string registeredPath = runCommand.Trim('"');
				if (!string.Equals(registeredPath, GetExecutablePath(), StringComparison.OrdinalIgnoreCase) && (IsCurrentInstall() || IsCurrentPortable() || !File.Exists(registeredPath)))
				{
					registryKey.SetValue(RunValueName, "\"" + GetExecutablePath() + "\"");
					AppLogger.Log("Startup entry pointed at " + registeredPath + "; now this copy.");
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Startup repair failed: " + exception.Message);
		}
	}

	public static void RemoveForCurrentInstall()
	{
		if (WindowsPackageIdentity.IsPackaged)
		{
			return;
		}
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
			if (registryKey?.GetValue(RunValueName) is string { Length: not 0 } runCommand
				&& string.Equals(runCommand.Trim('"'), GetExecutablePath(), StringComparison.OrdinalIgnoreCase))
			{
				registryKey.DeleteValue(RunValueName, throwOnMissingValue: false);
				AppLogger.Log("Removed the startup entry for this install.");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Startup cleanup failed: " + exception.Message);
		}
	}

	public static bool GetCachedEnabledState()
	{
		int cachedState = _cachedState;
		if (cachedState < 0)
		{
			return RefreshState();
		}
		QueueStateRefresh();
		return cachedState == 1;
	}

	public static void QueueStateRefresh()
	{
		Task.Run(RefreshState);
	}

	private static bool RefreshState()
	{
		if (TryReadEnabledState(QueryEnabled) is bool enabled)
			_cachedState = enabled ? 1 : 0;
		return _cachedState == 1;
	}

	public static bool ReadEnabledState() => TryReadEnabledState(QueryEnabled) ?? _cachedState == 1;

	private static bool QueryEnabled()
	{
		if (WindowsPackageIdentity.IsPackaged)
		{
			var state = StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult().State;
			return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
		}
		using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(RunKeyPath);
		return registryKey?.GetValue(RunValueName) is string { Length: > 0 };
	}

	internal static bool? TryReadEnabledState(Func<bool> readState)
	{
		try { return readState(); }
		catch (Exception exception)
		{
			AppLogger.Log("Startup query failed: " + exception.Message);
			return null;
		}
	}

	public static StartupChangeResult SetEnabled(bool enabled)
	{
		var result = ApplyStartupState(enabled, RequestChange, QueryEnabled);
		if (result.Enabled is bool actual)
			_cachedState = actual ? 1 : 0;
		return result;
	}

	internal static StartupChangeResult ApplyStartupState(bool enabled, Func<bool, bool> requestChange, Func<bool> readState)
	{
		bool accepted = false;
		try
		{
			accepted = requestChange(enabled);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Startup change failed: " + exception.Message);
		}
		bool? actual = TryReadEnabledState(readState);
		return new(accepted && actual == enabled, actual);
	}

	private static bool RequestChange(bool enabled)
	{
		if (WindowsPackageIdentity.IsPackaged)
		{
			var startupTask = StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult();
			if (enabled)
			{
				var state = startupTask.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
				return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
			}
			startupTask.Disable();
			return true;
		}
		using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
		if (registryKey == null) return false;
		if (enabled)
			registryKey.SetValue(RunValueName, "\"" + GetExecutablePath() + "\"");
		else
			registryKey.DeleteValue(RunValueName, throwOnMissingValue: false);
		return true;
	}
}
