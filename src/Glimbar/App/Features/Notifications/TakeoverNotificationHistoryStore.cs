using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Notifications;

internal sealed class TakeoverNotificationHistoryStore(string path)
{
	internal const int Capacity = 100;
	private const int MaximumFileBytes = 8 * 1024 * 1024;
	private readonly string _path = Path.GetFullPath(path);
	private readonly object _queueGate = new();
	private readonly object _loadGate = new();
	private Task _tail = Task.CompletedTask;
	private volatile SystemNotificationRecord[] _records = [];
	private bool _loaded;
	private bool _writeBlocked;
	private bool _needsPruneSave;
	private Action<string> _log = static message => Trace.TraceWarning(message);

	internal static TakeoverNotificationHistoryStore CreateDefault() => new(Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glimbar", "notification-history.dat"))
	{
		_log = AppLogger.Log
	};

	internal IReadOnlyList<SystemNotificationRecord> Snapshot => _records;

	internal SystemNotificationRecord[] Load()
	{
		lock (_loadGate)
		{
			if (_loaded) return [.. _records];
			_loaded = true;
			try
			{
				using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
				if (stream.Length > MaximumFileBytes) throw new InvalidDataException();
				using var reader = new StreamReader(stream, Encoding.UTF8);
				string json = DpapiStringProtector.Unprotect(reader.ReadToEnd());
				var records = JsonSerializer.Deserialize<SystemNotificationRecord[]>(json) ?? throw new JsonException();
				_records = KeepRecent(records, DateTimeOffset.UtcNow);
				_needsPruneSave = !records.SequenceEqual(_records);
			}
			catch (FileNotFoundException) { }
			catch (DirectoryNotFoundException) { }
			catch (Exception error)
			{
				_writeBlocked = true;
				_log($"Notification history load failed ({error.GetType().Name}); writes disabled.");
			}
			return [.. _records];
		}
	}

	internal Task<bool> SaveAsync(IReadOnlyList<SystemNotificationRecord> records)
	{
		SystemNotificationRecord[] snapshot = [.. records];
		return Enqueue(_ => snapshot);
	}

	internal Task<bool> UpsertAsync(SystemNotificationRecord record) => Enqueue(previous => [record, .. previous]);

	internal Task<bool> RemoveAsync(IReadOnlyList<string> sourceKeys)
	{
		var keys = new HashSet<string>(sourceKeys, StringComparer.Ordinal);
		return Enqueue(previous => previous.Where(record => !keys.Contains(record.SourceKey)), skipUnchanged: true);
	}

	internal Task FlushAsync()
	{
		lock (_queueGate) return _tail;
	}

	internal static SystemNotificationRecord[] KeepRecent(IEnumerable<SystemNotificationRecord> records, DateTimeOffset now)
	{
		long oldest = Math.Max(0, now.UtcTicks - TimeSpan.TicksPerDay * 7);
		return records.Where(record => record is not null && SystemNotificationMirrorRules.IsValid(record) &&
				record.CreationTimeUtcTicks >= oldest && record.CreationTimeUtcTicks <= now.UtcTicks)
			.OrderByDescending(record => record.CreationTimeUtcTicks)
			.DistinctBy(record => record.SourceKey, StringComparer.Ordinal)
			.Take(Capacity).ToArray();
	}

	private Task<bool> Enqueue(Func<SystemNotificationRecord[], IEnumerable<SystemNotificationRecord>> update, bool skipUnchanged = false)
	{
		lock (_queueGate)
		{
			var next = _tail.ContinueWith(_ => Save(update, skipUnchanged), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
			_tail = next;
			return next;
		}
	}

	private bool Save(Func<SystemNotificationRecord[], IEnumerable<SystemNotificationRecord>> update, bool skipUnchanged)
	{
		string? temporaryPath = null;
		try
		{
			Load();
			if (_writeBlocked) return false;
			var next = KeepRecent(update(_records), DateTimeOffset.UtcNow);
			if (skipUnchanged && !_needsPruneSave && next.SequenceEqual(_records)) return true;
			byte[] encrypted = Encoding.UTF8.GetBytes(DpapiStringProtector.Protect(JsonSerializer.Serialize(next)));
			if (encrypted.Length > MaximumFileBytes) throw new InvalidDataException();
			Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
			temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				stream.Write(encrypted);
				stream.Flush(flushToDisk: true);
			}
			File.Move(temporaryPath, _path, overwrite: true);
			_records = next;
			_needsPruneSave = false;
			return true;
		}
		catch (Exception error)
		{
			_log($"Notification history not saved ({error.GetType().Name}).");
			return false;
		}
		finally
		{
			if (temporaryPath is not null)
			{
				try { File.Delete(temporaryPath); }
				catch (Exception error) when (error is IOException or UnauthorizedAccessException)
				{
					_log($"Notification history temporary file not removed ({error.GetType().Name}).");
				}
			}
		}
	}
}
