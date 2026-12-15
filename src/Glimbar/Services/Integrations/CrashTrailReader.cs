using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.UiSupport;

namespace Glimbar.Services.Integrations;

internal static class CrashTrailReader
{
	private static readonly Regex GlimbarCrashEventPattern = new(
		"(Application|Faulting application name|P1):\\s*Glimbar\\.exe\\b",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private static string RunMarkerPath => Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "running.marker");

	public static void RecordStartup()
	{
		try
		{
			Directory.CreateDirectory(GlimbarAppDataPaths.RoamingDirectory);
			string markerPath = RunMarkerPath;
			if (File.Exists(markerPath))
			{
				DateTime previousRunStarted = File.GetLastWriteTime(markerPath);
				_ = Task.Run(() => LogPreviousRunCrashDetails(previousRunStarted));
			}

			File.WriteAllText(markerPath, Environment.ProcessId.ToString());
		}
		catch (Exception exception)
		{
			AppLogger.Log("Crash trail: " + exception.Message);
		}
	}

	public static bool IsRunMarkerForProcess(int processId)
	{
		try
		{
			return File.Exists(RunMarkerPath) && File.ReadAllText(RunMarkerPath).Trim() == processId.ToString(CultureInfo.InvariantCulture);
		}
		catch (Exception)
		{
			return false;
		}
	}

	public static void RemoveRunMarker()
	{
		try
		{
			File.Delete(RunMarkerPath);
		}
		catch (Exception)
		{
			// A marker left behind must not interrupt shutdown.
			return;
		}
	}

	private static void LogPreviousRunCrashDetails(DateTime startedAt)
	{
		try
		{
			List<string> events = ReadCrashEvents(startedAt);
			AppLogger.Log(events.Count == 0
				? $"Last run (started {startedAt:yyyy-MM-dd HH:mm}) ended without closing; Windows recorded no crash for it."
				: $"Last run (started {startedAt:yyyy-MM-dd HH:mm}) crashed. Windows recorded:{Environment.NewLine}{string.Join(Environment.NewLine, events)}");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Crash trail: could not read the event log: " + exception.Message);
		}
	}

	private static List<string> ReadCrashEvents(DateTime startedAt)
	{
		long lookbackMs = (long)Math.Clamp((DateTime.Now - startedAt).TotalMilliseconds + 60000.0, 60000.0, 604800000.0);
		string eventQuery = $"*[System[(Provider[@Name='Application Error'] or Provider[@Name='.NET Runtime'] or Provider[@Name='Windows Error Reporting']) and TimeCreated[timediff(@SystemTime) <= {lookbackMs}]]]";
		using Process? process = Process.Start(new ProcessStartInfo("wevtutil.exe", "qe Application /q:\"" + eventQuery + "\" /f:text /c:20 /rd:true")
		{
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true
		});
		if (process == null)
		{
			return new List<string>();
		}
		string queryOutput = process.StandardOutput.ReadToEnd();
		process.WaitForExit(10000);
		List<string> crashReports = new List<string>();
		string[] events = queryOutput.Split("Event[", StringSplitOptions.RemoveEmptyEntries);
		foreach (string eventText in events)
		{
			if (GlimbarCrashEventPattern.IsMatch(eventText))
			{
				IEnumerable<string> eventLines = (from line in eventText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
												  where !line.StartsWith("Log Name", StringComparison.Ordinal) && !line.StartsWith("Task", StringComparison.Ordinal) && !line.StartsWith("Keyword", StringComparison.Ordinal) && !line.StartsWith("User", StringComparison.Ordinal) && !line.StartsWith("Computer", StringComparison.Ordinal) && !line.StartsWith("OpCode", StringComparison.Ordinal)
												  select line).Take(18);
				crashReports.Add("  " + string.Join(Environment.NewLine + "  ", eventLines));
				if (crashReports.Count >= 3)
				{
					break;
				}
			}
		}
		return crashReports;
	}

	public static string? SaveCrashReport()
	{
		try
		{
			string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			string reportPath = Path.Combine(folderPath, $"Glimbar-report-{DateTime.Now:yyyyMMdd-HHmm}.zip");
			if (File.Exists(reportPath))
			{
				File.Delete(reportPath);
			}
			using ZipArchive zipArchive = ZipFile.Open(reportPath, ZipArchiveMode.Create);
			DateTime cutoff = FileTimestampPolicy.ComputeCutoff(DateTime.Now, Process.GetCurrentProcess().StartTime);
			string[] logPaths = new string[2]
			{
				GlimbarAppDataPaths.LogFile,
				GlimbarAppDataPaths.LogFile + ".old"
			};
			foreach (string logPath in logPaths)
			{
				List<string> recentLines = FileTimestampPolicy.FilterRecentEntries(ReadLogLines(logPath), cutoff).ToList();
				if (recentLines.Count == 0)
				{
					continue;
				}
				using StreamWriter streamWriter = new StreamWriter(zipArchive.CreateEntry(Path.GetFileName(logPath)).Open());
				if (logPath == GlimbarAppDataPaths.LogFile)
				{
					streamWriter.WriteLine($"(Saved report: the log from {cutoff:yyyy-MM-dd HH:mm} on; older lines are not in it)");
				}
				foreach (string item in recentLines)
				{
					streamWriter.WriteLine(PrivacyTextRedactor.Redact(item));
				}
			}
			string path = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "surface-safety.json");
			if (File.Exists(path))
			{
				using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				using Stream destination = zipArchive.CreateEntry(Path.GetFileName(path)).Open();
				fileStream.CopyTo(destination);
			}
			return reportPath;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Crash report not saved: " + exception.Message);
			return null;
		}
	}

	private static IEnumerable<string> ReadLogLines(string logPath)
	{
		if (!File.Exists(logPath))
		{
			yield break;
		}
		using FileStream stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		using StreamReader streamReader = new StreamReader(stream);
		while (true)
		{
			string? text = streamReader.ReadLine();
			if (text != null)
			{
				yield return text;
				continue;
			}
			break;
		}
	}
}
