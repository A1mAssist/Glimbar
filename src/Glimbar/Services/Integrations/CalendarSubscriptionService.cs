using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Services.Integrations;

internal sealed class CalendarSubscriptionService : IDisposable
{
	private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30L);

	private static readonly TimeSpan LookAhead = TimeSpan.FromDays(7);

	private static readonly TimeSpan FullRefreshInterval = TimeSpan.FromHours(6);

	private const int MaxCalendarSize = 33554432;

	private readonly HttpClient _client = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(15L)
	};

	private readonly Timer _timer;

	private string _source = "";

	private volatile IReadOnlyList<CalendarEvent> _events = Array.Empty<CalendarEvent>();

	private volatile string _lastError = "";

	private int _refreshing;

	private volatile int _generation;

	private int _loadedGeneration = -1;

	private EntityTagHeaderValue? _etag;

	private DateTimeOffset? _lastModified;

	private DateTime _fileLastWriteTime;

	private DateTime _lastLoadedAt;

	public event Action? CalendarChanged;

	public IReadOnlyList<CalendarEvent> GetEvents()
	{
		return _events;
	}

	public string GetLastError()
	{
		return _lastError;
	}

	public CalendarSubscriptionService()
	{
		_timer = new Timer(state => { _ = RefreshAsync(); }, null, Timeout.Infinite, Timeout.Infinite);
		_client.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
	}

	public void SetSubscriptionSource(string source)
	{
		source = source.Trim();
		if (source != _source)
		{
			_source = source;
			_generation++;
			_events = Array.Empty<CalendarEvent>();
			_lastError = "";
			if (source.Length == 0)
			{
				_timer.Change(-1, -1);
				NotifyCalendarChanged();
			}
			else
			{
				_timer.Change(TimeSpan.Zero, RefreshInterval);
			}
		}
	}

	public IReadOnlyList<CalendarEvent> GetUpcomingEvents(DateTimeOffset now, int maxCount)
		=> GetUpcomingEvents(now, maxCount, null);

	public IReadOnlyList<CalendarEvent> GetUpcomingEvents(DateTimeOffset now, int maxCount, IReadOnlyList<CalendarEvent>? previous)
	{
		var events = _events;
		if (events.Count == 0 || maxCount <= 0) return [];
		previous ??= [];
		// Entries can overlap. Check every end time in source order, even if the first
		// appointment is still active. Retain the displayed snapshot while it matches.
		int count = 0;
		List<CalendarEvent>? changed = null;
		for (int i = 0; i < events.Count && count < maxCount; i++)
		{
			var entry = events[i];
			if (entry.End <= now) continue;
			if (changed == null && (count >= previous.Count || !ReferenceEquals(previous[count], entry)))
			{
				changed = new(Math.Min(maxCount, events.Count));
				for (int j = 0; j < count; j++) changed.Add(previous[j]);
			}
			changed?.Add(entry);
			count++;
		}
		if (changed != null) return changed;
		if (count == 0) return [];
		if (count == previous.Count) return previous;
		var prefix = new CalendarEvent[count];
		for (int i = 0; i < count; i++) prefix[i] = previous[i];
		return prefix;
	}

	private static string? GetSubscriptionUrl(string source)
	{
		if (source.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
		{
			return "https://" + source.Substring("webcal://".Length);
		}
		if (source.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase))
		{
			return "https://" + source.Substring("webcals://".Length);
		}
		if (!source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return source;
	}

	private async Task RefreshAsync()
	{
		string source = _source;
		int generation = _generation;
		if (source.Length == 0 || Interlocked.Exchange(ref _refreshing, 1) == 1)
		{
			return;
		}
		try
		{
			bool forceRefresh = generation != _loadedGeneration || DateTime.UtcNow - _lastLoadedAt > FullRefreshInterval;
			if (generation != _loadedGeneration)
			{
				_etag = null;
				_lastModified = null;
				_fileLastWriteTime = default;
			}
			string? url = GetSubscriptionUrl(source);
			string? calendar = url is null ? await ReadLocalCalendarAsync(source, forceRefresh) : await DownloadCalendarAsync(url, forceRefresh);
			if (calendar is null)
			{
				_lastError = "";
				return;
			}
			DateTimeOffset now = DateTimeOffset.Now;
			IReadOnlyList<CalendarEvent> events = IcsCalendarParser.Parse(calendar, now.AddDays(-1.0), now + LookAhead);
			if (generation != _generation)
			{
				return;
			}
			_events = events;
			_loadedGeneration = generation;
			_lastLoadedAt = DateTime.UtcNow;
			_lastError = "";
		}
		catch (Exception exception)
		{
			_lastError = exception.Message;
			AppLogger.Log("Calendar refresh failed: " + exception.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _refreshing, 0);
			if (generation != _generation)
			{
				_ = Task.Run(RefreshAsync);
			}
		}
		NotifyCalendarChanged();
	}

	private async Task<string?> DownloadCalendarAsync(string url, bool forceRefresh)
	{
		using HttpRequestMessage httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, url);
		if (!forceRefresh && _etag != null)
		{
			httpRequestMessage.Headers.IfNoneMatch.Add(_etag);
		}
		else if (!forceRefresh && _lastModified is { } lastModified)
		{
			httpRequestMessage.Headers.IfModifiedSince = lastModified;
		}
		using HttpResponseMessage httpResponseMessage = await _client.SendAsync(httpRequestMessage, HttpCompletionOption.ResponseHeadersRead);
		if (httpResponseMessage.StatusCode == HttpStatusCode.NotModified)
		{
			return null;
		}
		httpResponseMessage.EnsureSuccessStatusCode();
		if (httpResponseMessage.Content.Headers.ContentLength > MaxCalendarSize)
		{
			throw new InvalidDataException("the calendar is too large");
		}
		await using Stream stream = await httpResponseMessage.Content.ReadAsStreamAsync();
		string calendar = await ReadCalendarAsync(new StreamReader(stream));
		_etag = httpResponseMessage.Headers.ETag;
		_lastModified = httpResponseMessage.Content.Headers.LastModified;
		return calendar;
	}

	private async Task<string?> ReadLocalCalendarAsync(string filePath, bool forceRefresh)
	{
		DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(filePath);
		if (!forceRefresh && lastWriteTimeUtc == _fileLastWriteTime)
		{
			return null;
		}
		await using FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
		string calendar = await ReadCalendarAsync(new StreamReader(stream));
		_fileLastWriteTime = lastWriteTimeUtc;
		return calendar;
	}

	private static async Task<string> ReadCalendarAsync(StreamReader reader)
	{
		using (reader)
		{
			StringBuilder calendar = new StringBuilder();
			char[] buffer = new char[16384];
			int charsRead;
			while ((charsRead = await reader.ReadAsync(buffer.AsMemory())) > 0)
			{
				if (calendar.Length + charsRead > MaxCalendarSize)
				{
					throw new InvalidDataException("the calendar is too large");
				}
				calendar.Append(buffer, 0, charsRead);
			}
			return calendar.ToString();
		}
	}

	private void NotifyCalendarChanged()
	{
		try
		{
			CalendarChanged?.Invoke();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Calendar change handler: " + exception.Message);
		}
	}

	public void Dispose()
	{
		_timer.Dispose();
		_client.Dispose();
	}
}
