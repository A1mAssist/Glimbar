using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Formatting;

namespace Glimbar.Platform.Windows;

internal sealed class ScreenTimeTracker
{
	public sealed record ScreenTimeDay(string Day, List<ScreenTimeEntry> Entries)
	{
		public string Day { get; set; } = Day;

		public List<ScreenTimeEntry> Entries { get; set; } = Entries;

		public override string ToString() => $"Saved {{ Day = {Day}, Entries = {Entries} }}";
	}

	public sealed record ScreenTimeEntry(string App, double Seconds, bool Game)
	{
		public string App { get; set; } = App;

		public double Seconds { get; set; } = Seconds;

		public bool Game { get; set; } = Game;

		public override string ToString() => $"SavedEntry {{ App = {App}, Seconds = {Seconds}, Game = {Game} }}";
	}

	private struct LastInputInfo
	{
		public uint Size;

		public uint TickCount;
	}

	private static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(5L);

	private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(1L);

	private static readonly TimeSpan MinSampleInterval = TimeSpan.FromSeconds(1L);

	private static readonly TimeSpan MaxSampleGap = TimeSpan.FromSeconds(30L);

	private readonly string _savePath;

	private readonly Dictionary<string, string> _appNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private AppTimeLog _log;

	private DateTime? _lastSample;

	private DateTime _lastSave = DateTime.MinValue;

	private bool _dirty;

	public ScreenTimeTracker(string savePath)
	{
		_savePath = savePath;
		_log = LoadTimeLog(savePath) ?? AppTimeLog.CreateEmpty(DateOnly.FromDateTime(DateTime.Now));
	}

	public AppTimeLog AppTimeLog => _log.AdvanceToDay(DateOnly.FromDateTime(DateTime.Now));

	public bool IsSampleDue() => _lastSample is not { } lastSample || DateTime.Now - lastSample >= MinSampleInterval;

	public void SampleForegroundApp(string processName, int processId, bool isGame, bool isMediaPlaying)
	{
		DateTime now = DateTime.Now;
		if (_lastSample is { } lastSample)
		{
			TimeSpan sampleInterval = now - lastSample;
			if (sampleInterval < MinSampleInterval)
			{
				return;
			}
			_lastSample = now;
			if (sampleInterval <= MaxSampleGap && processName.Length != 0 && (isGame || isMediaPlaying || GetIdleTime() <= IdleThreshold))
			{
				_log = _log.AddUsage(DateOnly.FromDateTime(now), GetAppName(processName, processId), sampleInterval, isGame);
				_dirty = true;
				if (now - _lastSave >= SaveInterval)
				{
					SaveIfDirty();
				}
			}
		}
		else
		{
			_lastSample = now;
		}
	}

	public void ResetSampleTime()
	{
		_lastSample = null;
	}

	public void SaveIfDirty()
	{
		_lastSave = DateTime.Now;
		if (!_dirty)
		{
			return;
		}
		try
		{
			File.WriteAllText(_savePath, JsonSerializer.Serialize(new ScreenTimeDay(_log.Day.ToString("yyyy-MM-dd"), (from entry in _log.Entries
																													  select new ScreenTimeEntry(entry.App, entry.Time.TotalSeconds, entry.Game)).ToList())));
			_dirty = false;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Screen time: save skipped: " + exception.Message);
		}
	}

	private static AppTimeLog? LoadTimeLog(string savePath)
	{
		try
		{
			if (!File.Exists(savePath))
			{
				return null;
			}
			ScreenTimeDay? savedDay = JsonSerializer.Deserialize<ScreenTimeDay>(File.ReadAllText(savePath));
			if (savedDay is null || !DateOnly.TryParseExact(savedDay.Day, "yyyy-MM-dd", out var day))
			{
				return null;
			}
			List<AppTimeEntry> list = new List<AppTimeEntry>();
			list.AddRange(savedDay.Entries.Select((ScreenTimeEntry entry) => new AppTimeEntry(entry.App, TimeSpan.FromSeconds(entry.Seconds), entry.Game)));
			return new AppTimeLog(day, list.AsReadOnly());
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is JsonException)
		{
			AppLogger.Log("Screen time: the saved day could not be read: " + exception.Message);
			return null;
		}
	}

	private string GetAppName(string processName, int processId)
	{
		if (_appNames.TryGetValue(processName, out string? cached))
			return cached;

		string name = ReadFileDescription(processId) ?? processName;
		if (name == processName && name.Length > 0)
			name = char.ToUpperInvariant(name[0]) + name[1..];
		_appNames[processName] = name;
		return name;
	}

	private static string? ReadFileDescription(int processId)
	{
		try
		{
			using var process = Process.GetProcessById(processId);
			string? description = process.MainModule?.FileVersionInfo.FileDescription?.Trim();
			return description is { Length: > 0 and <= 40 } ? description : null;
		}
		catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
		{
			return null;
		}
	}

	private static TimeSpan GetIdleTime()
	{
		LastInputInfo lastInput = new LastInputInfo
		{
			Size = (uint)Marshal.SizeOf<LastInputInfo>()
		};
		if (!GetLastInputInfo(ref lastInput))
		{
			return TimeSpan.Zero;
		}
		return TimeSpan.FromMilliseconds((uint)(Environment.TickCount - (int)lastInput.TickCount));
	}

	[DllImport("user32.dll", EntryPoint = "GetLastInputInfo")]
	private static extern bool GetLastInputInfo(ref LastInputInfo lastInputInfo);
}
