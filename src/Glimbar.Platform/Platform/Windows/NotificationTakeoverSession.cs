using System;
using System.IO;
using System.Text.Json;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

/// <summary>Call serially; construction is inert, and the first Update recovers an interrupted session.</summary>
internal sealed class NotificationTakeoverSession : IDisposable
{
	private sealed record Journal(string OriginalProfile, string TargetProfile);

	private const double CheckIntervalSeconds = 5;
	private readonly Func<string?> _readProfile;
	private readonly Func<string, bool> _setProfile;
	private readonly string _targetProfile;
	private readonly string _path;
	private double _nextCheck = double.NegativeInfinity;
	private bool _recoveryPending = true;
	private bool _startupRecovery = true;
	private bool _cleanupOnly;
	private bool _yielded;
	private bool _wanted;
	private bool _disposed;

	public NotificationTakeoverSession(Func<string?> readProfile, Func<string, bool> setProfile,
		string targetProfile, string? path = null)
	{
		ArgumentNullException.ThrowIfNull(readProfile);
		ArgumentNullException.ThrowIfNull(setProfile);
		ArgumentException.ThrowIfNullOrWhiteSpace(targetProfile);
		_readProfile = readProfile;
		_setProfile = setProfile;
		_targetProfile = targetProfile;
		_path = path ?? Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "notification-takeover.json");
	}

	public bool IsApplied { get; private set; }

	/// <summary>Use a monotonic clock. A manual profile change yields until wanted is toggled off and on.</summary>
	public void Update(bool wanted, double nowSeconds)
	{
		if (_disposed)
			return;
		if (wanted != _wanted)
		{
			_wanted = wanted;
			_nextCheck = double.NegativeInfinity;
			_yielded = false;
		}
		if (nowSeconds < _nextCheck)
			return;
		_nextCheck = nowSeconds + CheckIntervalSeconds;

		try
		{
			if (_recoveryPending)
			{
				if (!TryRecover())
					return;
				_recoveryPending = false;
				_startupRecovery = false;
				_cleanupOnly = false;
			}

			if (IsApplied)
			{
				if (wanted)
				{
					string? current = _readProfile();
					if (string.IsNullOrWhiteSpace(current) || current == _targetProfile)
						return;
					_yielded = true;
					_cleanupOnly = true;
				}
				IsApplied = false;
				_recoveryPending = true;
				if (TryRecover())
				{
					_recoveryPending = false;
					_cleanupOnly = false;
				}
				return;
			}

			if (!wanted || _yielded)
				return;
			string? original = _readProfile();
			if (string.IsNullOrWhiteSpace(original))
				return;
			_recoveryPending = true;
			SaveJournal(new Journal(original, _targetProfile));
			IsApplied = original == _targetProfile || _setProfile(_targetProfile);
			_recoveryPending = !IsApplied;
			if (!IsApplied)
				PlatformLog.Log("Notifications: could not apply the takeover Focus assist profile; will retry");
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Notifications: takeover Focus assist update failed: " + exception.Message);
		}
	}

	private bool TryRecover()
	{
		string json;
		try
		{
			json = File.ReadAllText(_path);
		}
		catch (FileNotFoundException)
		{
			return true;
		}
		catch (DirectoryNotFoundException)
		{
			return true;
		}
		Journal? journal = JsonSerializer.Deserialize<Journal>(json);
		if (journal is null || string.IsNullOrWhiteSpace(journal.OriginalProfile) ||
			string.IsNullOrWhiteSpace(journal.TargetProfile))
			throw new JsonException("Invalid Focus assist takeover journal");
		if (!_cleanupOnly)
		{
			string? current = _readProfile();
			if (string.IsNullOrWhiteSpace(current))
				return false;
			// An old manual choice must also survive startup with takeover still enabled.
			if (_startupRecovery && current != journal.TargetProfile)
				_yielded = true;
			if (current == journal.TargetProfile && current != journal.OriginalProfile &&
				!_setProfile(journal.OriginalProfile))
			{
				PlatformLog.Log("Notifications: could not restore the previous Focus assist profile; keeping the journal");
				return false;
			}
		}
		File.Delete(_path);
		return true;
	}

	private void SaveJournal(Journal journal)
	{
		if (Path.GetDirectoryName(_path) is { Length: > 0 } directory)
			Directory.CreateDirectory(directory);
		string temporaryPath = _path + ".tmp";
		using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			JsonSerializer.Serialize(stream, journal);
			stream.Flush(flushToDisk: true);
		}
		// Never replace a journal whose recovery has not completed.
		File.Move(temporaryPath, _path);
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		IsApplied = false;
		try
		{
			TryRecover();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Notifications: takeover Focus assist restore failed; keeping the journal: " + exception.Message);
		}
	}
}
