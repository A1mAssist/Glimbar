using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal sealed record KeptStartPins(WindowsStartMenuPinSnapshot Layout, IReadOnlyList<InstalledApp> Apps);

/// <summary>
/// The Start pins as they last resolved against the app list. A newly built Start menu draws
/// these at once; the Windows layout export, a PowerShell process that takes seconds, then
/// only has to confirm or replace them.
/// </summary>
internal static class WindowsStartPinsStore
{
	internal const string TestFileVariable = "GLIMBAR_TEST_START_PINS_FILE";
	private static readonly object _lock = new();

	public static KeptStartPins? Read()
	{
		lock (_lock)
		{
			return ReadFile();
		}
	}

	public static void Keep(WindowsStartMenuPinSnapshot layout, IReadOnlyList<InstalledApp> apps)
	{
		lock (_lock)
		{
			var kept = new KeptStartPins(layout, apps.ToArray());
			if (ReadFile() is { } current && current.Layout.Pins.SequenceEqual(kept.Layout.Pins) &&
				current.Apps.SequenceEqual(kept.Apps))
				return;
			WriteFile(kept);
		}
	}

	/// <summary>
	/// Builds the kept file during startup, off the UI thread, so the first Windows key press
	/// draws pins at once instead of waiting for the layout export.
	/// </summary>
	public static void WarmUp(Action<IReadOnlyList<InstalledApp>>? onPinnedApps = null)
	{
		Thread thread = new(() =>
		{
			try
			{
				if (Read() is { } kept)
				{
					Notify(kept.Apps);
					return;
				}
				IReadOnlyList<InstalledApp> apps = InstalledAppCatalog.GetInstalledApps();
				IReadOnlyList<StartFolderShortcut> shortcuts = RecentShortcutScanner.ScanStartMenuShortcuts();
				WindowsStartMenuPinSnapshot layout = WindowsStartMenuLayoutReader.ReadCurrent();
				if (layout.IsAvailable)
				{
					IReadOnlyList<InstalledApp> pinned = WindowsStartMenuLayoutReader.ResolvePinnedApps(layout.Pins, apps, shortcuts);
					Keep(layout, pinned);
					Notify(pinned);
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Start: the pinned-apps warm-up failed: " + exception.Message);
			}

			void Notify(IReadOnlyList<InstalledApp> pinned)
			{
				if (onPinnedApps is null)
					return;
				try
				{
					onPinnedApps(pinned);
				}
				catch (Exception exception)
				{
					PlatformLog.Log("Start: the pinned-app warm-up callback failed: " + exception.Message);
				}
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar start pins warm-up"
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private static string FilePath => Environment.GetEnvironmentVariable(TestFileVariable) is { Length: > 0 } testPath
		? testPath
		: Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "start-pins.json");

	private static KeptStartPins? ReadFile()
	{
		string path = FilePath;
		try
		{
			if (!File.Exists(path))
				return null;
			KeptStartPins? kept = JsonSerializer.Deserialize<KeptStartPins>(File.ReadAllText(path));
			if (kept is null || kept.Layout is not { IsAvailable: true, Pins: not null } || kept.Apps is null)
				return null;
			if (kept.Layout.Pins.Any(pin => pin is null || pin.Value.Length == 0) ||
				kept.Apps.Any(app => app is null || string.IsNullOrEmpty(app.Name) || string.IsNullOrEmpty(app.ShellPath)))
				return null;
			IReadOnlyList<InstalledApp> apps = kept.Apps
				.Select(app => new InstalledApp(app.Name, StartMenuPinPath.Expand(app.ShellPath)))
				.ToArray();
			return new KeptStartPins(new WindowsStartMenuPinSnapshot(true, kept.Layout.Pins), apps);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
			or NotSupportedException or ArgumentException)
		{
			PlatformLog.Log("Start: the kept pins could not be read: " + exception.Message);
			return null;
		}
	}

	private static void WriteFile(KeptStartPins kept)
	{
		string path = FilePath;
		try
		{
			if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
				Directory.CreateDirectory(directory);
			string temporaryPath = path + ".tmp";
			File.WriteAllText(temporaryPath, JsonSerializer.Serialize(kept));
			File.Move(temporaryPath, path, overwrite: true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
			or NotSupportedException or ArgumentException)
		{
			PlatformLog.Log("Start: the kept pins could not be saved: " + exception.Message);
		}
	}
}
