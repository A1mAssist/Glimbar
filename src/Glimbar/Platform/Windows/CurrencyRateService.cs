using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Platform.Windows;

internal sealed class CurrencyRateService : IDisposable
{
	private static readonly TimeSpan RefreshPeriod = TimeSpan.FromHours(1);
	private readonly object _sync = new();
	private readonly HttpClient _client;
	private readonly ITimer _timer;
	private (string Base, IReadOnlyList<string> Targets) _watch = ("USD", []);
	private volatile RatesSnapshot _snapshot = RatesSnapshot.Empty;
	private bool _enabled;
	private bool _disposed;
	private CancellationTokenSource? _pending;

	public event Action? RatesChanged;
	public RatesSnapshot Snapshot => _snapshot;

	public CurrencyRateService() : this(new HttpClientHandler()) { }

	internal CurrencyRateService(HttpMessageHandler handler, TimeProvider? clock = null)
	{
		_client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
		_client.DefaultRequestHeaders.UserAgent.ParseAdd(AppHttpHeaders.UserAgent);
		_timer = (clock ?? TimeProvider.System).CreateTimer(state => _ = RefreshAsync(scheduled: true),
			null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	public void Configure(string? currencyWatch)
	{
		var watch = TextLinkParser.ParsePair(currencyWatch);
		lock (_sync)
		{
			if (_disposed || (watch.Base == _watch.Base && watch.Targets.SequenceEqual(_watch.Targets))) return;
			_watch = watch;
			_snapshot = new(watch.Base, [], null, watch.Targets.Count == 0 ? "none" : "loading");
			ResetPolling();
		}
		RatesChanged?.Invoke();
	}

	public void SetEnabled(bool enabled)
	{
		lock (_sync)
		{
			if (_disposed || _enabled == enabled) return;
			_enabled = enabled;
			ResetPolling();
		}
	}

	private void ResetPolling()
	{
		var pending = _pending;
		_pending = null;
		pending?.Cancel();
		bool poll = _enabled && _watch.Targets.Count != 0;
		_timer.Change(poll ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, poll ? RefreshPeriod : Timeout.InfiniteTimeSpan);
	}

	internal async Task RefreshAsync(bool scheduled = false)
	{
		using var request = new CancellationTokenSource();
		(string Base, IReadOnlyList<string> Targets) watch;
		lock (_sync)
		{
			// Stopping a timer doesn't withdraw callbacks already queued by the thread pool.
			if (_disposed || (scheduled && !_enabled) || _watch.Targets.Count == 0 || _pending is not null) return;
			watch = _watch;
			_pending = request;
		}

		RatesSnapshot? response = null;
		try
		{
			string start = DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
			string uri = $"https://api.frankfurter.dev/v1/{start}..?base={watch.Base}&symbols={string.Join(",", watch.Targets)}";
			response = ParseRates(await _client.GetStringAsync(uri, request.Token).ConfigureAwait(false), watch.Base, watch.Targets);
		}
		catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException
			or InvalidDataException or FormatException or InvalidOperationException or KeyNotFoundException)
		{
			if (request.IsCancellationRequested) return;
			AppLogger.Log("Currency rates refresh failed: " + ex.Message);
		}

		lock (_sync)
		{
			// A late failure must not mark a newer currency selection offline.
			if (_pending != request) return;
			_pending = null;
			if (response != null) _snapshot = response;
			else if (_snapshot.Lines.Count == 0) _snapshot = _snapshot with { Note = "offline" };
		}
		RatesChanged?.Invoke();
	}

	internal static RatesSnapshot ParseRates(string json, string baseCode, IReadOnlyList<string> targets)
	{
		using var document = JsonDocument.Parse(json);
		var days = document.RootElement.GetProperty("rates").EnumerateObject()
			.Select(entry => (Day: DateOnly.ParseExact(entry.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture), Rates: entry.Value))
			.OrderBy(entry => entry.Day).ToArray();
		if (days.Length == 0) throw new InvalidDataException("no rates in the answer");
		var lines = new List<RateLine>();
		foreach (string code in targets)
		{
			var values = new List<double>();
			foreach (var day in days)
				if (day.Rates.TryGetProperty(code, out var rate)) values.Add(rate.GetDouble());
			if (values.Count == 0) continue;
			double? change = values.Count > 1 && values[^2] > 0 ? (values[^1] - values[^2]) / values[^2] * 100 : null;
			lines.Add(new(code, values[^1], change, values));
		}
		return new(baseCode, lines, days[^1].Day, lines.Count == 0 ? "unknown" : "");
	}

	public void Dispose()
	{
		lock (_sync)
		{
			if (_disposed) return;
			_disposed = true;
			_enabled = false;
			ResetPolling();
			_timer.Dispose();
		}
		_client.Dispose();
	}
}
