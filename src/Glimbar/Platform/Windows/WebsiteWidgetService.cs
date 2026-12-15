using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Platform.Windows;

internal sealed class WebsiteWidgetService : IDisposable
{
	private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1L);

	private readonly HttpClient _client;
	private readonly ITimer _timer;
	private readonly Lock _gate = new();

	private volatile IReadOnlyList<SiteStatus> _sites = Array.Empty<SiteStatus>();

	private bool _checking;
	private bool _disposed;
	private volatile bool _enabled;
	private int _generation;

	public event Action? SitesChanged;

	public WebsiteWidgetService() : this(new SocketsHttpHandler
	{
		AllowAutoRedirect = true,
		MaxAutomaticRedirections = 5
	}, TimeProvider.System) { }

	internal WebsiteWidgetService(HttpMessageHandler handler, TimeProvider clock)
	{
		_client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
		_client.DefaultRequestHeaders.UserAgent.ParseAdd(AppHttpHeaders.UserAgent);
		_timer = clock.CreateTimer(state => _ = CheckSitesAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	public IReadOnlyList<SiteStatus> GetSiteStatuses()
	{
		return _sites;
	}

	public void SetSites(IReadOnlyList<Uri> sites)
	{
		lock (_gate)
		{
			var previous = _sites;
			if (_disposed || previous.Select(site => site.Site).SequenceEqual(sites)) return;
			_sites = sites.Select(uri => previous.FirstOrDefault(site => site.Site == uri)
				?? new SiteStatus(uri, Array.Empty<SiteCheck>())).ToList().AsReadOnly();
			UpdateTimer();
		}
		SitesChanged?.Invoke();
	}

	public bool IsEnabled()
	{
		return _enabled;
	}

	public void SetEnabled(bool enabled)
	{
		lock (_gate)
		{
			if (_disposed || _enabled == enabled) return;
			_enabled = enabled;
			_generation++;
			UpdateTimer();
		}
	}

	private void UpdateTimer()
	{
		if (!_enabled || _sites.Count == 0) _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		else _timer.Change(_checking ? CheckInterval : TimeSpan.Zero, CheckInterval);
	}

	internal async Task CheckSitesAsync()
	{
		IReadOnlyList<SiteStatus> requested;
		int generation;
		lock (_gate)
		{
			if (!_enabled || _checking || _sites.Count == 0) return;
			_checking = true;
			generation = _generation;
			requested = _sites;
		}
		try
		{
			while (true)
			{
				var results = await Task.WhenAll(requested.Select(site => CheckSiteAsync(site.Site))).ConfigureAwait(false);
				lock (_gate)
				{
					if (!_enabled || _generation != generation) return;
					_sites = MergeResults(_sites, requested, results);
				}
				SitesChanged?.Invoke();
				lock (_gate)
				{
					if (!_enabled || _generation != generation) return;
					// A URL added while these requests were running should get its first
					// check now without checking unchanged URLs a second time.
					requested = _sites.Where(site => site.Checks.Count == 0).ToArray();
					if (requested.Count == 0) return;
				}
			}
		}
		finally
		{
			lock (_gate)
			{
				_checking = false;
				if (_enabled && (generation != _generation || _sites.Any(site => site.Checks.Count == 0))) UpdateTimer();
			}
		}
	}

	internal static IReadOnlyList<SiteStatus> MergeResults(IReadOnlyList<SiteStatus> current,
		IReadOnlyList<SiteStatus> requested, IReadOnlyList<SiteCheck> results)
	{
		// Settings can reorder or replace sites while requests are in flight.
		var addresses = requested.Select(site => site.Site).ToList();
		return current.Select(site =>
		{
			int index = addresses.IndexOf(site.Site);
			return index < 0 ? site : site.AddCheck(results[index]);
		}).ToList().AsReadOnly();
	}

	private async Task<SiteCheck> CheckSiteAsync(Uri site)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			int statusCode = await ReadStatusAsync(HttpMethod.Head, site).ConfigureAwait(false);
			if (statusCode is 405 or 501) statusCode = await ReadStatusAsync(HttpMethod.Get, site).ConfigureAwait(false);
			return new SiteCheck(statusCode < 400, statusCode, stopwatch.Elapsed.TotalMilliseconds, DateTimeOffset.Now);
		}
		catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is InvalidOperationException)
		{
			return new SiteCheck(false, null, null, DateTimeOffset.Now);
		}
	}

	private async Task<int> ReadStatusAsync(HttpMethod method, Uri site)
	{
		using var request = new HttpRequestMessage(method, site);
		using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
		return (int)response.StatusCode;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			_enabled = false;
			_timer.Dispose();
		}
		_client.Dispose();
	}
}
