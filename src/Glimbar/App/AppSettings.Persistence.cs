using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Glimbar.Core.UiSupport;
using Glimbar.Windowing;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	private static class DefaultStorage
	{
		internal static readonly SettingsStore Store = new(GlimbarAppDataPaths.SettingsFile)
		{
			Log = AppLogger.Log
		};
	}

	public static AppSettings Load() => DefaultStorage.Store.Load();

	public void Save() => DefaultStorage.Store.Save(this);

	public static void Save(Func<AppSettings> snapshot) => DefaultStorage.Store.Save(snapshot);
	internal static bool TrySave(AppSettings settings) => DefaultStorage.Store.TrySave(settings);
	internal static SettingsStore.StagedImport StageImport(ImportPreview preview) => DefaultStorage.Store.StageImport(preview);

	internal static AppSettings? ParseStoredJson(string json, Action<string>? log = null)
	{
		try
		{
			bool hasClipboardPreference, hasMenuBarCoexistence;
			using (JsonDocument document = JsonDocument.Parse(json))
			{
				hasClipboardPreference = document.RootElement.ValueKind == JsonValueKind.Object
					&& document.RootElement.TryGetProperty("ClipboardEnabled", out _);
				hasMenuBarCoexistence = document.RootElement.ValueKind == JsonValueKind.Object
					&& document.RootElement.TryGetProperty(nameof(MenuBarCoexistence), out _);
			}
			AppSettings? settings = JsonSerializer.Deserialize(json, AppJsonSerializerContext.Default.AppSettings);
			if (settings is null)
				return null;

			settings = settings.Normalize().AddMissingHotkeys(missing =>
				log?.Invoke("Settings: default hotkey added for " + string.Join(
					", ", missing.Select(static binding => binding.Action))));
			// Settings written before clipboard history was opt-in relied on the old default.
			if (!hasClipboardPreference)
				settings = settings with { ClipboardEnabled = true };
			// A dormant menu bar preference must not auto-hide Explorer on upgrade.
			if (!hasMenuBarCoexistence && !settings.CustomTaskbar && settings.MacMenuBar)
				settings = settings with { MacMenuBar = false };
			return settings with { CustomAgents = AgentNotifier.SanitizeNames(settings.CustomAgents) };
		}
		catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
		{
			// JSON exception messages can contain the offending value.
			return null;
		}
	}
}

internal sealed class SettingsStore(string path)
{
	private const int ReadAttempts = 3;
	private const int SaveAttempts = 6;
	private readonly Lock _gate = new();
	private readonly string _file = Path.GetFullPath(path);
	private string TemporaryFile => _file + ".tmp";
	private string BackupFile => _file + ".bak";

	private bool _preserveBeforeSave;
	private bool _writeInPlace;
	private bool _reportedBackupFailure;

	internal Action<string>? Log { get; init; }
	internal Action<string, string, string> ReplaceFile { get; init; } =
		static (source, target, backup) => File.Replace(source, target, backup, ignoreMetadataErrors: true);

	internal AppSettings Load()
	{
		lock (_gate)
		{
			if (!File.Exists(_file))
				return RecoverMissingFile() ?? new AppSettings();

			if (RecoverNewerTemporaryFile() is { } pending)
				return pending;

			string? json = ReadWithRetries(_file);
			if (json is null)
			{
				_preserveBeforeSave = true;
				Log?.Invoke("Settings could not be read. A copy is required before saving.");
			}
			else if (AppSettings.ParseStoredJson(json, Log) is { } settings)
			{
				return settings;
			}
			else
			{
				_preserveBeforeSave = !PreserveOriginal(move: true);
			}

			if (File.Exists(BackupFile) && ReadSettings(BackupFile) is { } backup)
			{
				Log?.Invoke("Using the settings backup from the previous save.");
				return backup;
			}

			Log?.Invoke("No usable settings backup was found. Using defaults.");
			return new AppSettings();
		}
	}

	private AppSettings? RecoverMissingFile()
	{
		// Only a pending .tmp signals an interrupted save. A lone .bak may follow a deliberate reset.
		foreach (string candidate in FileListPolicy.FindExistingVariants(_file, File.Exists))
		{
			if (ReadSettings(candidate) is not { } recovered)
				continue;

			Log?.Invoke("Recovered settings from an interrupted save.");
			try
			{
				File.Copy(candidate, _file, overwrite: false);
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException)
			{
				Log?.Invoke("Could not restore the recovered settings to the main file.");
			}
			return recovered;
		}
		return null;
	}

	private AppSettings? RecoverNewerTemporaryFile()
	{
		try
		{
			if (!File.Exists(TemporaryFile) ||
				!FileListPolicy.IsLater(File.GetLastWriteTimeUtc(_file), File.GetLastWriteTimeUtc(TemporaryFile)))
				return null;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return null;
		}

		string? json = ReadWithRetries(TemporaryFile);
		if (json is null || AppSettings.ParseStoredJson(json, Log) is not { } recovered)
			return null;

		Log?.Invoke("Using the newer temporary settings file.");
		try
		{
			// Keep unknown properties from the original document when completing an interrupted save.
			WriteInPlace(Encoding.UTF8.GetBytes(json));
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Log?.Invoke("Could not promote the newer settings. The temporary file remains available.");
		}
		return recovered;
	}

	private AppSettings? ReadSettings(string file) =>
		ReadWithRetries(file) is { } json ? AppSettings.ParseStoredJson(json, Log) : null;

	private string? ReadWithRetries(string file)
	{
		for (int attempt = 1; ; attempt++)
		{
			try
			{
				return File.ReadAllText(file);
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException)
			{
				if (attempt == ReadAttempts)
				{
					Log?.Invoke($"Settings read failed after {attempt} attempts ({error.GetType().Name}).");
					return null;
				}
				Thread.Sleep(100);
			}
		}
	}

	private bool PreserveOriginal(bool move)
	{
		string archive = FileListPolicy.FormatTimestampedName(_file, DateTime.Now);
		try
		{
			if (move)
				File.Move(_file, archive, overwrite: true);
			else
				File.Copy(_file, archive, overwrite: true);
			Log?.Invoke("Preserved the unreadable settings in a timestamped .bad file.");
			return true;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Log?.Invoke(move
				? "Could not move the invalid settings aside. A copy is required before saving."
				: "Skipped saving because the original settings still cannot be copied.");
			return false;
		}
	}

	internal void Save(AppSettings settings) => TrySave(settings);

	internal bool TrySave(AppSettings settings)
	{
		byte[] json = Serialize(settings);
		lock (_gate)
			return SaveCore(json);
	}

	internal void Save(Func<AppSettings> snapshot)
	{
		// Take the snapshot after earlier writers finish so a queued save cannot replay stale state.
		lock (_gate)
			SaveCore(Serialize(snapshot()));
	}

	private static byte[] Serialize(AppSettings settings) =>
		JsonSerializer.SerializeToUtf8Bytes(settings with { SettingsSchema = AppSettings.CurrentSettingsSchema },
			AppJsonSerializerContext.Default.AppSettings);

	// A rejected import must never be recovered as the regular settings.json.tmp on next launch.
	internal StagedImport StageImport(AppSettings.ImportPreview preview) =>
		new(this, preview, Stage(_file, Serialize(preview.Updated)));

	internal sealed class StagedImport(SettingsStore store, AppSettings.ImportPreview preview, string path) : IDisposable
	{
		internal AppSettings.ImportPreview Preview => preview;

		internal bool TryCommit()
		{
			lock (store._gate)
			{
				if (store._preserveBeforeSave) return false;
				bool replacing = File.Exists(store._file);
				try
				{
					if (File.Exists(store.TemporaryFile) && FileListPolicy.IsLater(File.GetLastWriteTimeUtc(path),
						File.GetLastWriteTimeUtc(store.TemporaryFile))) return false;
					store.Promote(path);
					return true;
				}
				catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
				{
					// ReplaceFile can fail after moving the original to .bak. A lone backup is
					// deliberately not loaded by normal startup, so restore it before reporting failure.
					if (replacing && !File.Exists(store._file) && File.Exists(store.BackupFile))
					{
						try { File.Copy(store.BackupFile, store._file); }
						catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException)
						{
							store.Log?.Invoke("The original settings remain in the settings backup.");
						}
					}
					store.Log?.Invoke($"Settings import failed ({error.GetType().Name}).");
					return false;
				}
			}
		}

		public void Dispose() => RemoveStage(path);
	}

	internal static void Export(string path, AppSettings settings)
	{
		path = Path.GetFullPath(path);
		if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
			path.StartsWith(GlimbarAppDataPaths.RoamingDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
			throw new InvalidDataException();
		string stage = Stage(path, AppSettings.Transfer.Export(settings));
		try { File.Move(stage, path, overwrite: true); }
		finally { RemoveStage(stage); }
	}

	private static string Stage(string path, byte[] bytes)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		string stage = path + "." + Guid.NewGuid().ToString("N") + ".stage";
		try
		{
			WriteAndFlush(stage, bytes, FileShare.None, FileMode.CreateNew);
			return stage;
		}
		catch
		{
			RemoveStage(stage);
			throw;
		}
	}

	private static void RemoveStage(string path)
	{
		try { File.Delete(path); }
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			AppLogger.Log($"Settings staging file could not be removed ({error.GetType().Name}).");
		}
	}

	private bool SaveCore(byte[] json)
	{
		if (_preserveBeforeSave && File.Exists(_file) && !PreserveOriginal(move: false))
			return false;
		_preserveBeforeSave = false;

		for (int attempt = 1; ; attempt++)
		{
			try
			{
				if (Path.GetDirectoryName(_file) is { } directory)
					Directory.CreateDirectory(directory);

				if (_writeInPlace)
					WriteInPlace(json);
				else
					WriteAndReplace(json);
				return true;
			}
			catch (IOException error) when (!_writeInPlace && (error.HResult & 0xffff) is >= 1175 and <= 1177)
			{
				// Windows failed one of the replace steps. Start a full retry budget in the new mode.
				_writeInPlace = true;
				attempt = 0;
				Log?.Invoke("Windows could not replace the settings file. Future saves will write in place.");
			}
			catch (IOException) when (attempt < SaveAttempts)
			{
				Log?.Invoke($"Settings save attempt {attempt} failed. Retrying.");
				Thread.Sleep(50 << (attempt - 1));
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				Log?.Invoke($"Settings save failed ({error.GetType().Name}).");
				return false;
			}
		}
	}

	private void WriteAndReplace(byte[] json)
	{
		try
		{
			WriteAndFlush(TemporaryFile, json, FileShare.None);
		}
		catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
		{
			// Another program has the staging file open. Keep atomic replacement and backup rotation.
			string staging = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				WriteAndFlush(staging, json, FileShare.None);
				Promote(staging);
			}
			finally
			{
				if (File.Exists(staging)) File.Delete(staging);
			}
			return;
		}
		Promote(TemporaryFile);
	}

	private void Promote(string staging)
	{
		if (!File.Exists(_file))
		{
			File.Move(staging, _file);
			return;
		}

		try
		{
			ReplaceFile(staging, _file, BackupFile);
		}
		catch (PlatformNotSupportedException)
		{
			File.Copy(_file, BackupFile, overwrite: true);
			File.Move(staging, _file, overwrite: true);
		}
	}

	private void WriteInPlace(byte[] json)
	{
		try
		{
			if (File.Exists(_file))
				File.Copy(_file, BackupFile, overwrite: true);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			if (!_reportedBackupFailure)
				Log?.Invoke("Could not update the settings backup. Saving without a new backup.");
			_reportedBackupFailure = true;
		}

		WriteAndFlush(_file, json, FileShare.Read);
		try
		{
			File.Delete(TemporaryFile);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Log?.Invoke($"Settings saved. Could not remove the temporary file ({error.GetType().Name}).");
		}
	}

	private static void WriteAndFlush(string file, byte[] json, FileShare share, FileMode mode = FileMode.Create)
	{
		using var stream = new FileStream(file, mode, FileAccess.Write, share);
		stream.Write(json);
		stream.Flush(flushToDisk: true);
	}
}
