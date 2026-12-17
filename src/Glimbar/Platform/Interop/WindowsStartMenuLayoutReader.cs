using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Platform.Interop;

internal sealed record WindowsStartMenuPinSnapshot(bool IsAvailable, IReadOnlyList<WindowsStartPinReference> Pins, string? FailureReason = null);

internal static class WindowsStartMenuLayoutReader
{
	private static readonly TimeSpan _exportTimeout = TimeSpan.FromSeconds(8);
	private static readonly object _cacheLock = new();
	private static WindowsStartMenuPinSnapshot? _cachedSnapshot;
	private static DateTime _cacheExpiresUtc;

	public static WindowsStartMenuPinSnapshot ReadCurrent()
	{
		lock (_cacheLock)
		{
			if (_cachedSnapshot is { } cached && DateTime.UtcNow < _cacheExpiresUtc)
				return cached;

			_cachedSnapshot = ExportCurrentLayout();
			_cacheExpiresUtc = DateTime.UtcNow.Add(_cachedSnapshot.IsAvailable ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(5));
			return _cachedSnapshot;
		}
	}

	public static void InvalidateCache()
	{
		lock (_cacheLock)
		{
			_cachedSnapshot = null;
			_cacheExpiresUtc = default;
		}
	}

	internal static IReadOnlyList<InstalledApp> ResolvePinnedApps(
		IReadOnlyList<WindowsStartPinReference> pins,
		IReadOnlyList<InstalledApp> installedApps,
		IReadOnlyList<StartFolderShortcut> shortcuts)
	{
		List<InstalledApp> resolved = new(pins.Count);
		foreach (WindowsStartPinReference pin in pins)
		{
			if (pin.Kind is WindowsStartPinKind.PackagedApp or WindowsStartPinKind.DesktopAppId)
			{
				string shellPath = InstalledAppCatalog.AppsFolderPrefix + pin.Value;
				InstalledApp? installed = installedApps.FirstOrDefault(app => string.Equals(app.ShellPath, shellPath, StringComparison.OrdinalIgnoreCase));
				resolved.Add(installed ?? new InstalledApp(GetPackagedFallbackName(pin.Value), shellPath));
				continue;
			}
			if (pin.Kind == WindowsStartPinKind.SecondaryTile)
			{
				if (Uri.TryCreate(pin.Value, UriKind.Absolute, out Uri? uri) &&
					(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
					uri.UserInfo.Length == 0)
					resolved.Add(new InstalledApp(pin.DisplayName ?? uri.Host, uri.AbsoluteUri));
				continue;
			}

			string linkPath = Environment.ExpandEnvironmentVariables(pin.Value);
			StartFolderShortcut? shortcut = shortcuts.FirstOrDefault(item => string.Equals(item.Path, linkPath, StringComparison.OrdinalIgnoreCase));
			resolved.Add(new InstalledApp(shortcut?.Name ?? Path.GetFileNameWithoutExtension(linkPath), linkPath));
		}
		return resolved.AsReadOnly();
	}

	private static WindowsStartMenuPinSnapshot ExportCurrentLayout()
	{
		// Export-StartLayout replaces a file on the user's profile volume. TEMP may be on another drive.
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"Glimbar-StartLayout-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			string powershellPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
			ProcessStartInfo startInfo = new(powershellPath)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			startInfo.ArgumentList.Add("-NoLogo");
			startInfo.ArgumentList.Add("-NoProfile");
			startInfo.ArgumentList.Add("-NonInteractive");
			startInfo.ArgumentList.Add("-Command");
			startInfo.Environment["GLIMBAR_LAYOUT_FILE"] = path;
			startInfo.ArgumentList.Add("Export-StartLayout -LiteralPath $env:GLIMBAR_LAYOUT_FILE -ErrorAction Stop");

			using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows PowerShell did not start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync();
			Task<string> error = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(_exportTimeout))
			{
				StopExportProcess(process);
				if (!File.Exists(path))
					return Unavailable($"Export-StartLayout timed out after {_exportTimeout.TotalSeconds:0} seconds.");
			}
			if (File.Exists(path))
				return new WindowsStartMenuPinSnapshot(true, WindowsStartMenuPinLayout.Parse(File.ReadAllText(path)));
			if (process.ExitCode != 0 && Task.WaitAll([output, error], 500))
				return Unavailable(string.IsNullOrWhiteSpace(error.Result) ? output.Result.Trim() : error.Result.Trim());
			return Unavailable("Export-StartLayout did not produce a pinnedList JSON file.");
		}
		catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception or AggregateException)
		{
			return Unavailable(exception.Message);
		}
		finally
		{
			try
			{
				if (File.Exists(path))
					File.Delete(path);
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
	}

	private static void StopExportProcess(Process process)
	{
		try
		{
			if (!process.HasExited)
				process.Kill(entireProcessTree: true);
		}
		catch (InvalidOperationException) { }
		process.WaitForExit(500);
	}

	private static WindowsStartMenuPinSnapshot Unavailable(string detail)
	{
		AppLogger.Log("Start: Windows pinned apps could not be read: " + (detail.Length == 0 ? "Export-StartLayout failed." : detail));
		return new WindowsStartMenuPinSnapshot(false, Array.Empty<WindowsStartPinReference>(), detail.Length == 0 ? "Export-StartLayout failed." : detail);
	}

	private static string GetPackagedFallbackName(string appId)
	{
		int separator = appId.LastIndexOf('!');
		return separator >= 0 && separator < appId.Length - 1 ? appId[(separator + 1)..] : appId;
	}
}
