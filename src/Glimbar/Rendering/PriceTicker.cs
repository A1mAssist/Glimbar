using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering;

internal sealed class PriceTicker : IDisposable
{
	private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(2L);

	private readonly HttpClient _client;
	private readonly ITimer _timer;
	private readonly TimeProvider _clock;
	private readonly Lock _gate = new();
	private readonly HashSet<PriceAlert> _armedAlerts = [];
	private volatile string _symbols = "";
	private IReadOnlyList<PriceAlert> _alerts = [];
	private volatile IReadOnlyList<Quote> _quotes = [];
	private volatile string _statusMessage = "";
	private bool _sessionInactive;
	private volatile bool _widgetPanelVisible;
	private bool _disposed;
	private long? _lastRefresh;
	private CancellationTokenSource? _pending;

	public event Action? QuotesChanged;
	public event Action<string>? AlertTriggered;

	public IReadOnlyList<Quote> GetQuotes() => _quotes;
	public string GetStatusMessage() => _statusMessage;
	public bool HasSymbols() => _symbols.Length != 0;

	public PriceTicker() : this(new HttpClientHandler(), TimeProvider.System) { }

	internal PriceTicker(HttpMessageHandler handler, TimeProvider clock)
	{
		_client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
		_client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 " + PlatformHttpHeaders.UserAgent);
		_clock = clock;
		_timer = clock.CreateTimer(state => _ = RefreshQuotesAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		SystemEvents.SessionSwitch += OnSessionSwitch;
	}

	private bool NeedsQuotes => !_disposed && !_sessionInactive && HasSymbols() && (_widgetPanelVisible || _alerts.Count != 0);

	public void SetWidgetPanelVisible(bool visible)
	{
		if (_widgetPanelVisible == visible) return;
		lock (_gate)
		{
			_widgetPanelVisible = visible;
			ScheduleRefresh();
		}
	}

	private void OnSessionSwitch(object? sender, SessionSwitchEventArgs args)
	{
		switch (args.Reason)
		{
			case SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLock:
				SetSessionInactive(true);
				break;
			case SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionUnlock:
				SetSessionInactive(false);
				break;
		}
	}

	internal void SetSessionInactive(bool inactive)
	{
		lock (_gate)
		{
			_sessionInactive = inactive;
			ScheduleRefresh();
		}
	}

	// One timer per active watch. A slow response cannot start another poll in parallel.
	private void ScheduleRefresh()
	{
		if (_disposed) return;
		if (!NeedsQuotes)
		{
			_timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
			CancelRefresh();
			return;
		}
		if (_pending is not null) return;
		var delay = _lastRefresh is long stamp ? RefreshInterval - _clock.GetElapsedTime(stamp) : TimeSpan.Zero;
		_timer.Change(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
	}

	private void CancelRefresh()
	{
		var pending = _pending;
		_pending = null;
		pending?.Cancel();
	}

	public void ConfigureSymbolsAndAlerts(string expression)
	{
		var (alerts, symbols) = PriceAlert.Parse(expression.Trim());
		lock (_gate)
		{
			if (_disposed || (symbols == _symbols && alerts.SequenceEqual(_alerts))) return;
			_alerts = alerts;
			_armedAlerts.Clear();
			_armedAlerts.UnionWith(alerts);
			if (symbols != _symbols)
			{
				CancelRefresh();
				_symbols = symbols;
				_quotes = [];
				_statusMessage = "";
			}
			_lastRefresh = null;
			ScheduleRefresh();
		}
		QuotesChanged?.Invoke();
	}

	internal async Task RefreshQuotesAsync()
	{
		string requested;
		CancellationTokenSource request;
		lock (_gate)
		{
			if (!NeedsQuotes || _pending is not null) return;
			requested = _symbols;
			_pending = request = new CancellationTokenSource();
		}
		using (request)
		{
			var symbols = CryptoQuoteSource.ParseSymbols(requested);
			var quotes = new List<Quote>();
			string status;
			try
			{
				if (symbols.Crypto.Count > 0)
				{
					string ids = string.Join(",", symbols.Crypto.Select(CryptoQuoteSource.ResolveAlias));
					string url = "https://api.coingecko.com/api/v3/simple/price?ids=" + ids + "&vs_currencies=usd&include_24hr_change=true";
					var response = await _client.GetStringAsync(url, request.Token).ConfigureAwait(false);
					quotes.AddRange(CryptoQuoteSource.ParseQuickQuotes(response, symbols.Crypto));
				}
				foreach (string symbol in symbols.Yahoo)
				{
					request.Token.ThrowIfCancellationRequested();
					string url = "https://query1.finance.yahoo.com/v8/finance/chart/" + Uri.EscapeDataString(symbol) + "?range=1d&interval=1d";
					var response = await _client.GetStringAsync(url, request.Token).ConfigureAwait(false);
					if (CryptoQuoteSource.ParseChartQuote(response) is { } quote) quotes.Add(quote);
				}
				status = quotes.Count == 0 ? "No prices for those symbols" : "";
			}
			catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ObjectDisposedException or UriFormatException)
			{
				if (request.IsCancellationRequested) return;
				status = "Prices unavailable";
				AppLogger.Log("Ticker fetch failed: " + exception.Message);
			}
			List<string> messages;
			lock (_gate)
			{
				if (_pending != request) return;
				_pending = null;
				_lastRefresh = _clock.GetTimestamp();
				_statusMessage = status;
				if (quotes.Count != 0 || _quotes.Count == 0) _quotes = quotes;
				messages = EvaluateAlerts(_alerts, _armedAlerts, quotes);
				ScheduleRefresh();
			}
			QuotesChanged?.Invoke();
			foreach (string message in messages) AlertTriggered?.Invoke(message);
		}
	}

	internal static List<string> EvaluateAlerts(IReadOnlyList<PriceAlert> alerts, HashSet<PriceAlert> armed, IReadOnlyList<Quote> quotes)
	{
		var messages = new List<string>();
		foreach (PriceAlert alert in alerts)
		{
			Quote? quote = quotes.FirstOrDefault(alert.Matches);
			if (quote is null) continue;
			if (!alert.IsTriggered(quote)) armed.Add(alert);
			else if (armed.Remove(alert)) messages.Add(alert.Describe(quote));
		}
		return messages;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			CancelRefresh();
			_timer.Dispose();
		}
		SystemEvents.SessionSwitch -= OnSessionSwitch;
		_client.Dispose();
	}
}
