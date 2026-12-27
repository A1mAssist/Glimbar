using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Glimbar.Platform.Windows;

internal readonly record struct SystemNotificationRead(
	SystemNotificationAccessStatus Access, IReadOnlyList<SystemNotificationRecord>? Records = null);

/// <summary>Reads Windows toasts through the opt-in UserNotificationListener API. Never logs notification text.</summary>
internal sealed class SystemNotificationReader
{
	private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
	private readonly Dictionary<string, (string Name, string Family)> _apps = new(StringComparer.Ordinal);
	private readonly SystemNotificationBatch _batch = new();
	private long _expireAppsAt;

	public static SystemNotificationAccessStatus GetAccessStatus()
	{
		try
		{
			return Map(UserNotificationListener.Current.GetAccessStatus());
		}
		catch (Exception)
		{
			return SystemNotificationAccessStatus.Unavailable;
		}
	}

	// Must be called from the UI thread: WinRT shows the consent prompt on the calling window.
	public static async Task<SystemNotificationAccessStatus> RequestAccessAsync()
	{
		try
		{
			UserNotificationListenerAccessStatus status = await UserNotificationListener.Current.RequestAccessAsync().AsTask();
			return Map(status);
		}
		catch (Exception)
		{
			return SystemNotificationAccessStatus.Unavailable;
		}
	}

	public async Task<SystemNotificationRead> ReadSnapshotAsync(IReadOnlyList<SystemNotificationRecord>? previous)
	{
		SystemNotificationAccessStatus access = SystemNotificationAccessStatus.Unavailable;
		try
		{
			UserNotificationListener listener = UserNotificationListener.Current;
			access = Map(listener.GetAccessStatus());
			if (access != SystemNotificationAccessStatus.Allowed)
				return new(access);
			var data = await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().WaitAsync(ReadTimeout).ConfigureAwait(false);
			// Refresh display names after app/language changes without keeping WinRT objects alive.
			long now = Environment.TickCount64;
			if (now >= _expireAppsAt)
			{
				_apps.Clear();
				_expireAppsAt = now + 300_000;
			}
			_batch.Begin(previous);
			foreach (UserNotification item in data)
			{
				try { Map(item); }
				catch (Exception) { } // One malformed toast should not drop the rest of the snapshot.
			}
			return new(access, _batch.Complete(previous));
		}
		catch (UnauthorizedAccessException)
		{
			access = SystemNotificationAccessStatus.Denied;
			return new(access);
		}
		catch (Exception)
		{
			// A timeout while allowed is not an empty notification center.
			return new(access);
		}
		finally
		{
			if (access != SystemNotificationAccessStatus.Allowed) _apps.Clear();
			_batch.Clear();
		}
	}

	public static Task<bool> TryRemoveAsync(SystemNotificationRecord record) => Task.Run(() =>
	{
		try
		{
			UserNotificationListener listener = UserNotificationListener.Current;
			if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
				return false;
			// Takeover may already have removed this toast, and Windows can reuse its ID.
			var current = listener.GetNotification(record.Id);
			if (current == null || current.CreationTime.UtcTicks != record.CreationTimeUtcTicks ||
				!string.Equals(current.AppInfo?.AppUserModelId?.Trim(), record.AppUserModelId, StringComparison.OrdinalIgnoreCase))
				return true;
			listener.RemoveNotification(record.Id);
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	});

	private void Map(UserNotification item)
	{
		var info = item.AppInfo;
		string id = info?.AppUserModelId?.Trim() ?? "";
		if (info is null || id.Length == 0)
			return;
		if (!_apps.TryGetValue(id, out var app)) app = ReadApp(id, info);

		// Windows can replace the content without changing either the ID or creation time.
		_batch.BeginText();
		try
		{
			foreach (var binding in item.Notification.Visual.Bindings)
				foreach (var element in binding.GetTextElements())
					_batch.AddLine(element?.Text);
		}
		catch (Exception) { }
		_batch.Add(item.Id, item.CreationTime.UtcTicks, id, app.Name, app.Family);
	}

	private (string Name, string Family) ReadApp(string id, AppInfo info)
	{
		string name = "", family = "";
		try { name = info.DisplayInfo?.DisplayName?.Trim() ?? ""; }
		catch (Exception) { }
		try { family = info.PackageFamilyName?.Trim() ?? ""; }
		catch (Exception) { return (name, ""); }
		if (name.Length > 0 && _apps.Count < 256) _apps.Add(id, (name, family));
		return (name, family);
	}

	private static SystemNotificationAccessStatus Map(UserNotificationListenerAccessStatus status) => status switch
	{
		UserNotificationListenerAccessStatus.Allowed => SystemNotificationAccessStatus.Allowed,
		UserNotificationListenerAccessStatus.Denied => SystemNotificationAccessStatus.Denied,
		UserNotificationListenerAccessStatus.Unspecified => SystemNotificationAccessStatus.Unspecified,
		_ => SystemNotificationAccessStatus.Unavailable
	};
}

// One poll at a time owns this scratch space. Only the sorted, published array survives a read.
internal sealed class SystemNotificationBatch
{
	private readonly Dictionary<uint, SystemNotificationRecord> _previous = [];
	private readonly List<SystemNotificationRecord> _records = [];
	private readonly List<string> _lines = [];
	private bool _changed;

	internal void Begin(IReadOnlyList<SystemNotificationRecord>? previous)
	{
		_changed = false;
		if (previous is null) return;
		for (int i = 0; i < previous.Count; i++) _previous[previous[i].Id] = previous[i];
	}

	internal void BeginText() => _lines.Clear();

	internal void AddLine(string? text)
	{
		if (text?.Trim() is { Length: > 0 } line && !_lines.Contains(line))
			_lines.Add(line);
	}

	internal void Add(uint id, long ticks, string aumid, string name, string family)
	{
		if (_lines.Count == 0) return;
		string title = _lines[0];
		var body = CollectionsMarshal.AsSpan(_lines)[1..];
		if (_previous.Remove(id, out var old) && old.CreationTimeUtcTicks == ticks && old.AppUserModelId == aumid
			&& old.AppName == name && old.PackageFamilyName == family && old.Title == title && Matches(old.Body, body))
		{
			_records.Add(old);
			return;
		}
		_changed = true;
		_records.Add(new(id, ticks, aumid, name, title, string.Join('\n', body), family));
	}

	private static bool Matches(ReadOnlySpan<char> body, ReadOnlySpan<string> lines)
	{
		for (int i = 0; i < lines.Length; i++)
		{
			if (i > 0)
			{
				if (body.IsEmpty || body[0] != '\n') return false;
				body = body[1..];
			}
			if (!body.StartsWith(lines[i], StringComparison.Ordinal)) return false;
			body = body[lines[i].Length..];
		}
		return body.IsEmpty;
	}

	internal IReadOnlyList<SystemNotificationRecord> Complete(IReadOnlyList<SystemNotificationRecord>? previous)
	{
		// WinRT does not promise stable ordering. A permutation alone needs neither sorting nor publication.
		if (!_changed && previous is not null && _records.Count == previous.Count) return previous;
		_records.Sort(static (left, right) =>
		{
			int byTime = left.CreationTimeUtcTicks.CompareTo(right.CreationTimeUtcTicks);
			if (byTime != 0) return byTime;
			int byId = left.Id.CompareTo(right.Id);
			return byId != 0 ? byId : string.CompareOrdinal(left.AppUserModelId, right.AppUserModelId);
		});
		return _records.ToArray();
	}

	internal void Clear()
	{
		_previous.Clear();
		_records.Clear();
		_lines.Clear();
	}
}
