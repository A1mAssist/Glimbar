using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Services.Integrations;

internal sealed class LyricsService : IDisposable
{
	public sealed record LyricsResult
	{
		public string Key { get; set; }

		public LyricSheet? Sheet { get; set; }

		public bool Pending { get; set; }

		public bool Failed { get; set; }

		public LyricsResult(string key, LyricSheet? sheet, bool pending, bool failed = false)
		{
			this.Key = key;
			this.Sheet = sheet;
			this.Pending = pending;
			this.Failed = failed;
		}

		public void Deconstruct(out string key, out LyricSheet? sheet, out bool pending, out bool failed)
		{
			key = Key;
			sheet = Sheet;
			pending = Pending;
			failed = Failed;
		}
	}

	public sealed class LyricsRequestState
	{
		public readonly Dictionary<string, string?> ResponsesByUrl = new();

		public int RequestCount;
	}

	private static readonly TimeSpan LookupDelay = TimeSpan.FromSeconds(1.5);

	private static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(30L);

	private static readonly TimeSpan RateLimitBackoff = TimeSpan.FromMinutes(2L);

	private const int CacheCapacity = 60;

	private const string ApiBaseUrl = "https://lrclib.net/api/";

	private readonly HttpClient _httpClient = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(15L)
	};

	private readonly object _syncRoot = new object();

	private readonly Dictionary<string, LyricSheet> _sheetsByKey = new Dictionary<string, LyricSheet>();

	private readonly LinkedList<string> _cacheOrder = new LinkedList<string>();

	private CancellationTokenSource? _pendingRequest;

	private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;

	private bool _enabled;

	private string _activeKey = "";

	private volatile LyricsResult _currentLyrics = new LyricsResult("", null, false);

	public event Action? LyricsChanged;

	public LyricsResult CurrentLyrics => _currentLyrics;

	public LyricsService()
	{
		_httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
	}

	public void SetEnabled(bool enabled)
	{
		lock (_syncRoot)
		{
			if (_enabled == enabled)
			{
				return;
			}
			_enabled = enabled;
			if (enabled)
			{
				return;
			}
			CancelPendingRequest();
			_activeKey = "";
			_currentLyrics = new LyricsResult("", null, false);
		}
		LyricsChanged?.Invoke();
	}

	public void RequestLyrics(string requestKey, string artist, string title, string album,
		TimeSpan duration, LyricTimings timings = LyricTimings.Any)
	{
		CancellationTokenSource? cancellationSource = null;
		lock (_syncRoot)
		{
			if (!_enabled || requestKey == _activeKey)
			{
				return;
			}
			_activeKey = requestKey;
			CancelPendingRequest();
			if (_sheetsByKey.TryGetValue(requestKey, out LyricSheet? cachedSheet))
			{
				_currentLyrics = new LyricsResult(requestKey, cachedSheet, false);
			}
			else
			{
				bool previouslyFailed = _currentLyrics.Key == requestKey && _currentLyrics.Failed;
				_currentLyrics = new LyricsResult(requestKey, null, true, previouslyFailed);
				cancellationSource = (_pendingRequest = new CancellationTokenSource());
			}
		}
		LyricsChanged?.Invoke();
		if (cancellationSource != null)
		{
			_ = RunRequestAsync(requestKey, artist, title, album, duration, timings, cancellationSource);
		}
	}

	private void CancelPendingRequest()
	{
		if (_pendingRequest is not { } pending)
		{
			return;
		}
		_pendingRequest = null;
		try
		{
			pending.Cancel();
		}
		catch (ObjectDisposedException)
		{
			// The completed request already released its cancellation source.
			return;
		}
	}

	private async Task RunRequestAsync(string requestKey, string artist, string title, string album,
		TimeSpan duration, LyricTimings timings, CancellationTokenSource cancellationSource)
	{
		try
		{
			await FetchLyricsAsync(requestKey, artist, title, album, duration, timings, cancellationSource.Token);
		}
		finally
		{
			lock (_syncRoot)
			{
				if (_pendingRequest == cancellationSource)
				{
					_pendingRequest = null;
				}
			}
			cancellationSource.Dispose();
		}
	}

	private async Task FetchLyricsAsync(string requestKey, string artist, string title, string album,
		TimeSpan duration, LyricTimings timings, CancellationToken cancellationToken)
	{
		LyricSheet? lyricSheet = null;
		bool failed = false;
		try
		{
			await Task.Delay(LookupDelay, cancellationToken);
			bool backingOff;
			lock (_syncRoot)
			{
				backingOff = DateTimeOffset.UtcNow < _retryAfter;
			}
			if (backingOff)
			{
				failed = true;
			}
			else
			{
				LyricsRequestState requestState = new LyricsRequestState();
				string matchForm = "the same track, from a browser";
				if (timings == LyricTimings.SameTrackOnly)
				{
					lyricSheet = await FindSameTrackAsync(requestState, artist, title, duration, cancellationToken);
				}
				if (lyricSheet is null)
				{
					(lyricSheet, matchForm) = await FindLyricsAsync(requestState, artist, title, album,
						timings == LyricTimings.Any ? duration : TimeSpan.Zero, cancellationToken);
					if (lyricSheet is not null && timings != LyricTimings.Any)
					{
						lyricSheet = LyricsDocumentParser.StripTimestamps(lyricSheet);
						matchForm += timings == LyricTimings.None
							? ", untimed (no timing from this player)"
							: ", untimed (a browser, and no timings certain to be this recording's)";
					}
				}
				if (lyricSheet is null)
				{
					lyricSheet = FindTitleMatch(requestState, artist, title);
					if (lyricSheet is not null)
					{
						matchForm = "untimed (only words fit)";
					}
				}
				string description = lyricSheet is null ? "none found" : $"{lyricSheet.Lines.Count} lines, {matchForm}";
				AppLogger.Log($"Lyrics: {description} after {requestState.RequestCount} request(s), length {duration.TotalSeconds:0} s");
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			return;
		}
		catch (Exception error)
		{
			AppLogger.Log("Lyrics: " + error.Message);
			failed = true;
			lock (_syncRoot)
			{
				if (_retryAfter < DateTimeOffset.UtcNow + FailureBackoff)
				{
					_retryAfter = DateTimeOffset.UtcNow + FailureBackoff;
				}
			}
		}
		lock (_syncRoot)
		{
			if (_activeKey != requestKey || _currentLyrics.Key != requestKey || !_currentLyrics.Pending)
			{
				return;
			}
			if (lyricSheet is not null)
			{
				CacheSheet(requestKey, lyricSheet);
			}
			_currentLyrics = new LyricsResult(requestKey, lyricSheet, false, failed);
			if (failed)
			{
				_activeKey = "";
			}
		}
		LyricsChanged?.Invoke();
	}

	private static LyricSheet? FindTitleMatch(LyricsRequestState request, string artist, string title)
	{
		string parsedTitle = LyricsDocumentParser.ParseArtistAndTitle(artist, title).Title;
		string[] titles = new string[2]
		{
			LyricsDocumentParser.CleanTitle(title),
			parsedTitle
		}.Where((string text) => text.Length > 0).Distinct().ToArray();
		foreach (string? response in request.ResponsesByUrl.Values)
		{
			foreach (string candidateTitle in titles)
			{
				LyricSheet? lyricSheet = LyricsDocumentParser.SelectByTitle(response, candidateTitle);
				if (lyricSheet is not null)
				{
					return lyricSheet;
				}
			}
		}
		return null;
	}

	private async Task<LyricSheet?> FindSameTrackAsync(LyricsRequestState request, string artist, string title, TimeSpan duration, CancellationToken cancellationToken)
	{
		LyricsQuery[] queries = new LyricsQuery[2]
		{
			new LyricsQuery(LyricsQueryKind.Get, artist.Trim(), title.Trim(), "", "", ""),
			new LyricsQuery(LyricsQueryKind.Search, LyricsDocumentParser.TrimArtistNoise(artist), LyricsDocumentParser.CleanTitle(title), "", "", "")
		};
		foreach (LyricsQuery query in queries)
		{
			if (query.IsAskable && query.Artist.Length != 0)
			{
				LyricSheet? lyricSheet = LyricsDocumentParser.SelectByArtistAndTitle(await GetResponseAsync(request, query.BuildUrl(duration), cancellationToken), artist, title, duration);
				if (lyricSheet is not null)
				{
					return lyricSheet;
				}
			}
		}
		return null;
	}

	private async Task<(LyricSheet? Sheet, string Form)> FindLyricsAsync(LyricsRequestState request,
		string artist, string title, string album, TimeSpan duration, CancellationToken cancellationToken)
	{
		foreach (LyricsQuery query in LyricsDocumentParser.BuildQueries(artist, title, album))
		{
			LyricSheet? lyricSheet = query.Kind == LyricsQueryKind.Get
				? await FetchExactMatchAsync(request, query, duration, cancellationToken)
				: await SearchLyricsAsync(request, query, duration, cancellationToken);
			if (lyricSheet is not null)
			{
				return (Sheet: lyricSheet, Form: query.Form);
			}
		}
		return (Sheet: null, Form: "");
	}

	private async Task<LyricSheet?> FetchExactMatchAsync(LyricsRequestState request, LyricsQuery query, TimeSpan duration, CancellationToken cancellationToken)
	{
		string? response = await GetResponseAsync(request, query.BuildUrl(duration), cancellationToken);
		if (response != null)
		{
			LyricSheet? lyricSheet = LyricsDocumentParser.ParseJson(response);
			if (lyricSheet is not null && LyricsDocumentParser.CoversDuration(lyricSheet, duration))
			{
				if (!LyricsDocumentParser.IsOverrun(lyricSheet, duration))
				{
					return lyricSheet;
				}
				LyricsQuery searchQuery = query with { Kind = LyricsQueryKind.Search, Album = "" };
				LyricSheet? alternateSheet = await SearchLyricsAsync(request, searchQuery, duration, cancellationToken);
				return (alternateSheet is not null && LyricsDocumentParser.GetTailGap(alternateSheet, duration) < LyricsDocumentParser.GetTailGap(lyricSheet, duration)) ? alternateSheet : lyricSheet;
			}
		}
		return null;
	}

	private async Task<LyricSheet?> SearchLyricsAsync(LyricsRequestState request, LyricsQuery query, TimeSpan duration, CancellationToken cancellationToken)
	{
		string? response = await GetResponseAsync(request, query.BuildUrl(duration), cancellationToken);
		return (response == null) ? null : LyricsDocumentParser.SelectByDuration(response, duration, query.Match);
	}

	private async Task<string?> GetResponseAsync(LyricsRequestState request, string relativeUrl, CancellationToken cancellationToken)
	{
		if (request.ResponsesByUrl.TryGetValue(relativeUrl, out string? cachedResponse))
		{
			return cachedResponse;
		}
		string? response = await DownloadResponseAsync(request, relativeUrl, cancellationToken);
		request.ResponsesByUrl[relativeUrl] = response;
		return response;
	}

	private async Task<string?> DownloadResponseAsync(LyricsRequestState request, string relativeUrl, CancellationToken cancellationToken)
	{
		request.RequestCount++;
		HttpResponseMessage httpResponseMessage = await _httpClient.GetAsync(ApiBaseUrl + relativeUrl, cancellationToken);
		if (httpResponseMessage.StatusCode == HttpStatusCode.ServiceUnavailable)
		{
			httpResponseMessage.Dispose();
			await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);
			request.RequestCount++;
			httpResponseMessage = await _httpClient.GetAsync(ApiBaseUrl + relativeUrl, cancellationToken);
		}
		using (httpResponseMessage)
		{
			if (httpResponseMessage.StatusCode == HttpStatusCode.NotFound)
			{
				return null;
			}
			int statusCode = (int)httpResponseMessage.StatusCode;
			if (statusCode >= 400 && statusCode < 500 && httpResponseMessage.StatusCode != HttpStatusCode.TooManyRequests)
			{
				AppLogger.Log($"Lyrics: LRCLIB refused a {relativeUrl.Substring(0, relativeUrl.IndexOf('?'))} request ({(int)httpResponseMessage.StatusCode})");
				return null;
			}
			if (httpResponseMessage.StatusCode == HttpStatusCode.TooManyRequests || httpResponseMessage.StatusCode >= HttpStatusCode.InternalServerError)
			{
				TimeSpan timeSpan = TimeSpan.FromSeconds(Math.Clamp(((httpResponseMessage.StatusCode != HttpStatusCode.TooManyRequests) ? FailureBackoff : (httpResponseMessage.Headers.RetryAfter?.Delta ?? RateLimitBackoff)).TotalSeconds, 10.0, 600.0));
				lock (_syncRoot)
				{
					_retryAfter = DateTimeOffset.UtcNow + timeSpan;
				}
				throw new HttpRequestException($"LRCLIB answered {(int)httpResponseMessage.StatusCode}; trying again in {timeSpan.TotalSeconds:0} s");
			}
			httpResponseMessage.EnsureSuccessStatusCode();
			return await httpResponseMessage.Content.ReadAsStringAsync(cancellationToken);
		}
	}

	private void CacheSheet(string requestKey, LyricSheet sheet)
	{
		if (_sheetsByKey.ContainsKey(requestKey))
		{
			_cacheOrder.Remove(requestKey);
		}
		_sheetsByKey[requestKey] = sheet;
		_cacheOrder.AddFirst(requestKey);
		while (_cacheOrder.Count > CacheCapacity && _cacheOrder.Last is { } oldest)
		{
			_sheetsByKey.Remove(oldest.Value);
			_cacheOrder.RemoveLast();
		}
	}

	public void Dispose()
	{
		lock (_syncRoot)
		{
			CancelPendingRequest();
		}
		_httpClient.Dispose();
	}
}
