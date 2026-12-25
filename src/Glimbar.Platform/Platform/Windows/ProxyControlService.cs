using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Proxy;
using Microsoft.Win32;

namespace Glimbar.Platform.Windows;

internal sealed class ProxyControlService : IDisposable
{
	private const int MaxSamples = 40;
	private const string DelayProbeUrl = "https://www.gstatic.com/generate_204";

	private readonly HttpClient _http;
	private readonly Func<string, string, IReadOnlyList<ProxyConnection>> _discover;
	private readonly SemaphoreSlim _transportGate = new(1, 1);
	private readonly SemaphoreSlim _refresh = new(0, 1);
	private readonly object _sync = new();
	private readonly Queue<float> _downloadSamples = new();
	private readonly Queue<float> _uploadSamples = new();

	private CancellationTokenSource? _loopCts;
	private ProxySnapshot _snapshot = ProxySnapshot.Disabled;
	private ProxyConnection? _active;
	private ProxyTrafficTracker _traffic = new();
	private bool _enabled;
	private bool _disposed;
	private string _manualAddress = "";
	private string _manualSecret = "";
	private int _revision;
	private volatile bool _surfaceVisible;
	private long _lastProxiesAtMs;
	private long _lastSystemProxyAtMs;
	private bool _hasDelayOverride;
	private string _delayOverrideGroup = "";
	private string _delayOverrideNode = "";
	private ProxyMode _delayOverrideMode;
	private int? _delayOverrideDelay;

	public event Action? Changed;

	public ProxyControlService() : this(new SocketsHttpHandler
	{
		UseProxy = false,
		AllowAutoRedirect = false,
		ConnectTimeout = TimeSpan.FromMilliseconds(1200),
		PooledConnectionLifetime = TimeSpan.FromMinutes(2)
	}, ProxyClientDiscovery.Discover) { }

	internal ProxyControlService(HttpMessageHandler handler, Func<string, string, IReadOnlyList<ProxyConnection>> discover)
	{
		_discover = discover;
		_http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
	}

	public ProxySnapshot Snapshot
	{
		get
		{
			lock (_sync)
				return _snapshot;
		}
	}

	public void Configure(bool enabled, string? manualAddress, string? manualSecret)
	{
		string address = manualAddress?.Trim() ?? "";
		string secret = manualSecret?.Trim() ?? "";
		CancellationTokenSource? oldCancellation = null;
		bool changed = false;
		lock (_sync)
		{
			if (_disposed || (_enabled == enabled && _manualAddress == address && _manualSecret == secret))
				return;
			oldCancellation = _loopCts;
			oldCancellation?.Cancel();
			_loopCts = null;
			_active = null;
			_revision++;
			_enabled = enabled;
			_manualAddress = address;
			_manualSecret = secret;
			_lastProxiesAtMs = 0;
			_lastSystemProxyAtMs = 0;
			ResetTrafficLocked();
			if (!enabled)
			{
				_snapshot = ProxySnapshot.Disabled;
			}
			else
			{
				_snapshot = new ProxySnapshot { Enabled = true, State = ProxyConnectionState.Connecting };
				CancellationTokenSource cancellation = new();
				_loopCts = cancellation;
				int revision = _revision;
				CancellationToken token = cancellation.Token;
				_ = Task.Run(() => RunLoopAsync(revision, token));
			}
			changed = true;
		}
		oldCancellation?.Dispose();
		if (changed)
			NotifyChanged();
	}

	public void SetSurfaceVisible(bool visible)
	{
		if (_surfaceVisible == visible) return;
		_surfaceVisible = visible;
		if (visible) RequestRefresh();
	}

	public void RequestRefresh()
	{
		lock (_sync)
		{
			if (_enabled && !_disposed && _refresh.CurrentCount == 0)
				_refresh.Release();
		}
	}

	public void Reconnect()
	{
		CancellationTokenSource? oldCancellation;
		lock (_sync)
		{
			if (_disposed || !_enabled)
				return;
			oldCancellation = _loopCts;
			oldCancellation?.Cancel();
			_revision++;
			_active = null;
			_lastProxiesAtMs = 0;
			_lastSystemProxyAtMs = 0;
			ResetTrafficLocked();
			_snapshot = _snapshot with
			{
				State = ProxyConnectionState.Connecting,
				Busy = false,
				DelayTesting = false,
				ActionState = ProxyActionState.None,
				DownloadBytesPerSecond = 0.0,
				UploadBytesPerSecond = 0.0,
				DownloadSamples = Array.Empty<float>(),
				UploadSamples = Array.Empty<float>()
			};
			CancellationTokenSource cancellation = new();
			_loopCts = cancellation;
			int revision = _revision;
			CancellationToken token = cancellation.Token;
			_ = Task.Run(() => RunLoopAsync(revision, token));
		}
		oldCancellation?.Dispose();
		NotifyChanged();
	}

	public async Task SetModeAsync(ProxyMode mode)
	{
		if (!BeginAction(delayTesting: false, out int revision, out CancellationToken token,
			out ProxyConnection? active, out ProxySnapshot current))
			return;
		if (active is null || current.Mode == mode)
		{
			EndAction(revision);
			return;
		}
		bool acquired = false;
		try
		{
			if (!await _transportGate.WaitAsync(1800, token).ConfigureAwait(false))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			acquired = true;
			if (!IsActive(revision, active))
				return;
			string body = JsonSerializer.Serialize(new { mode = ProxyApiParser.FormatModeValue(mode) });
			ProxyHttpResponse response = await SendAsync(active, HttpMethod.Patch, "/configs", body, 2200, token)
				.ConfigureAwait(false);
			if (IsUnauthorized(response.StatusCode))
			{
				SetActionFailure(revision, ProxyActionState.Unauthorized);
				return;
			}
			if (!IsSuccess(response.StatusCode))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			await RefreshAfterActionAsync(active, revision, token).ConfigureAwait(false);
		}
		catch (ProxyUnauthorizedException)
		{
			SetActionFailure(revision, ProxyActionState.Unauthorized);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception)
		{
			SetActionFailure(revision, ProxyActionState.Failed);
		}
		finally
		{
			if (acquired)
				_transportGate.Release();
			EndAction(revision);
		}
	}

	public async Task SelectNodeAsync(string nodeName)
	{
		if (!ProxyApiParser.IsUsableNodeName(nodeName))
			return;
		if (!BeginAction(delayTesting: false, out int revision, out CancellationToken token,
			out ProxyConnection? active, out ProxySnapshot current))
			return;
		if (active is null || current.SelectedName == nodeName)
		{
			EndAction(revision);
			return;
		}
		if (!current.Nodes.Any(node => string.Equals(node.Name, nodeName, StringComparison.Ordinal)))
		{
			EndAction(revision);
			return;
		}
		bool acquired = false;
		try
		{
			if (!await _transportGate.WaitAsync(1800, token).ConfigureAwait(false))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			acquired = true;
			if (!IsActive(revision, active))
				return;
			string group = Uri.EscapeDataString(current.GroupName);
			string body = JsonSerializer.Serialize(new Dictionary<string, string> { ["name"] = nodeName });
			ProxyHttpResponse response = await SendAsync(active, HttpMethod.Put, "/proxies/" + group, body, 2400, token)
				.ConfigureAwait(false);
			if (IsUnauthorized(response.StatusCode))
			{
				SetActionFailure(revision, ProxyActionState.Unauthorized);
				return;
			}
			if (!IsSuccess(response.StatusCode))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			await RefreshAfterActionAsync(active, revision, token).ConfigureAwait(false);
		}
		catch (ProxyUnauthorizedException)
		{
			SetActionFailure(revision, ProxyActionState.Unauthorized);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception)
		{
			SetActionFailure(revision, ProxyActionState.Failed);
		}
		finally
		{
			if (acquired)
				_transportGate.Release();
			EndAction(revision);
		}
	}

	public async Task TestDelayAsync()
	{
		if (!BeginAction(delayTesting: true, out int revision, out CancellationToken token,
			out ProxyConnection? active, out ProxySnapshot current))
			return;
		if (active is null || current.CurrentNode.Length == 0)
		{
			EndAction(revision);
			return;
		}
		bool acquired = false;
		try
		{
			if (!await _transportGate.WaitAsync(1800, token).ConfigureAwait(false))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			acquired = true;
			if (!IsActive(revision, active))
				return;
			string path = $"/proxies/{Uri.EscapeDataString(current.CurrentNode)}/delay?url={Uri.EscapeDataString(DelayProbeUrl)}&timeout=3000";
			ProxyHttpResponse response;
			try
			{
				response = await SendAsync(active, HttpMethod.Get, path, null, 4500, token).ConfigureAwait(false);
			}
			catch (TimeoutException)
			{
				ApplyDelayResult(revision, current.CurrentNode, null, ProxyActionState.DelayTimedOut);
				return;
			}
			if (IsUnauthorized(response.StatusCode))
			{
				SetActionFailure(revision, ProxyActionState.Unauthorized);
				return;
			}
			if (response.StatusCode is 408 or 503 or 504)
			{
				ApplyDelayResult(revision, current.CurrentNode, null, ProxyActionState.DelayTimedOut);
				return;
			}
			if (!IsSuccess(response.StatusCode) || !ProxyApiParser.TryParseDelay(response.Body, out int delay))
			{
				SetActionFailure(revision, ProxyActionState.Failed);
				return;
			}
			ApplyDelayResult(revision, current.CurrentNode, delay, ProxyActionState.None);
		}
		catch (ProxyUnauthorizedException)
		{
			SetActionFailure(revision, ProxyActionState.Unauthorized);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception)
		{
			SetActionFailure(revision, ProxyActionState.Failed);
		}
		finally
		{
			if (acquired)
				_transportGate.Release();
			EndAction(revision);
		}
	}

	private async Task RunLoopAsync(int revision, CancellationToken cancellationToken)
	{
		try
		{
			bool refresh = false;
			while (!cancellationToken.IsCancellationRequested)
			{
				ProxyConnection? active;
				lock (_sync)
					active = revision == _revision ? _active : null;

				if (active is not null)
				{
					try
					{
						await PollActiveAsync(active, revision, refresh, cancellationToken).ConfigureAwait(false);
						refresh = await _refresh.WaitAsync(1000, cancellationToken).ConfigureAwait(false);
						continue;
					}
					catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
					{
						break;
					}
					catch (ProxyUnauthorizedException)
					{
						ClearActive(revision, active, ProxyConnectionState.Unauthorized);
						await _refresh.WaitAsync(350, cancellationToken).ConfigureAwait(false);
						continue;
					}
					catch (Exception)
					{
						ClearActive(revision, active, ProxyConnectionState.Unavailable);
						await _refresh.WaitAsync(1200, cancellationToken).ConfigureAwait(false);
						continue;
					}
				}

				string address;
				string secret;
				lock (_sync)
				{
					if (revision != _revision)
						return;
					address = _manualAddress;
					secret = _manualSecret;
				}

				IReadOnlyList<ProxyConnection> candidates = _discover(address, secret);
				if (candidates.Count == 0)
				{
					PublishFailure(revision, ProxyConnectionState.NoClient, ProxyClientKind.None, "");
					await _refresh.WaitAsync(3000, cancellationToken).ConfigureAwait(false);
					continue;
				}

				ProxySnapshot? connected = null;
				ProxyConnection? connectedTo = null;
				bool unauthorized = false;
				ProxyClientKind lastClient = ProxyClientKind.None;
				string lastEndpoint = "";
				foreach (ProxyConnection candidate in candidates)
				{
					try
					{
						connected = await ProbeAsync(candidate, revision, cancellationToken).ConfigureAwait(false);
						connectedTo = candidate;
						break;
					}
					catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
					{
						return;
					}
					catch (ProxyUnauthorizedException)
					{
						unauthorized = true;
						lastClient = candidate.Client;
						lastEndpoint = ProxyClientDiscovery.DescribeEndpoint(candidate);
					}
					catch (Exception)
					{
						lastClient = candidate.Client;
						lastEndpoint = ProxyClientDiscovery.DescribeEndpoint(candidate);
					}
				}

				if (connected is not null && connectedTo is not null)
				{
					lock (_sync)
					{
						if (revision != _revision)
							return;
						_active = connectedTo;
					}
					PublishSnapshot(revision, connected);
					refresh = await _refresh.WaitAsync(250, cancellationToken).ConfigureAwait(false);
					continue;
				}

				PublishFailure(revision,
					unauthorized ? ProxyConnectionState.Unauthorized : ProxyConnectionState.Unavailable,
					lastClient, lastEndpoint);
				await _refresh.WaitAsync(unauthorized ? 1200 : 3000, cancellationToken).ConfigureAwait(false);
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
	}

	private async Task<ProxySnapshot> ProbeAsync(
		ProxyConnection connection,
		int revision,
		CancellationToken cancellationToken)
	{
		await _transportGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			EnsureCurrent(revision, cancellationToken);
			ProxyClientKind kind = connection.Client;
			if (connection.Client == ProxyClientKind.Compatible)
			{
				try
				{
					ProxyHttpResponse hello = await SendAsync(connection, HttpMethod.Get, "/", null, 800, cancellationToken)
						.ConfigureAwait(false);
					if (IsUnauthorized(hello.StatusCode))
						throw new ProxyUnauthorizedException();
					if (IsSuccess(hello.StatusCode) && ProxyApiParser.IsConcordHello(hello.Body))
						kind = ProxyClientKind.FlClash;
				}
				catch (TimeoutException)
				{
				}
			}
			ProxyHttpResponse version = await SendAsync(connection, HttpMethod.Get, "/version", null, 1600, cancellationToken)
				.ConfigureAwait(false);
			RequireSuccess(version.StatusCode);
			// Probe once in full to validate the controller and seed traffic before the first panel opens.
			return await FetchStateUnderGateAsync(
				connection, revision, cancellationToken, fullProxies: true, resetTraffic: true, kind).ConfigureAwait(false);
		}
		finally
		{
			_transportGate.Release();
		}
	}

	private async Task PollActiveAsync(
		ProxyConnection active,
		int revision,
		bool refresh,
		CancellationToken cancellationToken)
	{
		await _transportGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			EnsureCurrent(revision, cancellationToken);
			bool fetchProxies = refresh || Environment.TickCount64 - _lastProxiesAtMs >= 5000;
			ProxySnapshot snapshot = await FetchStateUnderGateAsync(
				active, revision, cancellationToken, fetchProxies, resetTraffic: false,
				Snapshot.Client, details: _surfaceVisible).ConfigureAwait(false);
			PublishSnapshot(revision, snapshot);
		}
		finally
		{
			_transportGate.Release();
		}
	}

	private async Task<ProxySnapshot> FetchStateUnderGateAsync(
		ProxyConnection connection,
		int revision,
		CancellationToken cancellationToken,
		bool fullProxies,
		bool resetTraffic,
		ProxyClientKind clientKind,
		bool details = true)
	{
		ProxySnapshot current = Snapshot;
		ProxyMode? parsed = await ProxyHttpTransport.SendAsync<ProxyMode?>(_http, connection, HttpMethod.Get,
			"/configs", null, 1800, cancellationToken, static (status, body) =>
			{
				RequireSuccess(status);
				return ProxyApiParser.TryParseMode(body.Span, out var mode) ? mode : null;
			}).ConfigureAwait(false);
		ProxyMode mode = parsed ?? current.Mode;
		long now = Environment.TickCount64;
		bool systemEnabled = current.SystemProxyEnabled;
		string systemServer = current.SystemProxyServer;
		if (resetTraffic || _lastSystemProxyAtMs == 0 || now - _lastSystemProxyAtMs >= 2000)
		{
			(systemEnabled, systemServer) = ReadSystemProxy();
			_lastSystemProxyAtMs = now;
		}
		if (!details)
		{
			// Keep the last graph and counters intact: hidden polls are not zero-traffic samples.
			if (mode == current.Mode && systemEnabled == current.SystemProxyEnabled && systemServer == current.SystemProxyServer)
				return current;
			// A selector from the old mode must not be clickable while the first visible fetch is pending.
			if (mode != current.Mode)
			{
				lock (_sync) _hasDelayOverride = false;
				current = current with { GroupName = "", CurrentNode = "", SelectedName = "", CurrentDelayMs = null, Nodes = [] };
			}
			return current with { Mode = mode, SystemProxyEnabled = systemEnabled, SystemProxyServer = systemServer };
		}

		var totals = await ReadTrafficAsync(connection, cancellationToken).ConfigureAwait(false);
		ProxyProxies? proxies = null;
		if (fullProxies || current.Nodes.Count == 0 || mode != current.Mode)
		{
			proxies = await ReadProxiesAsync(connection, mode, cancellationToken).ConfigureAwait(false);
			_lastProxiesAtMs = Environment.TickCount64;
		}
		lock (_sync)
		{
			EnsureCurrent(revision, cancellationToken);
			if (resetTraffic) ResetTrafficLocked();
			if (proxies is not null && _hasDelayOverride)
			{
				if (_delayOverrideGroup == proxies.GroupName && _delayOverrideNode == proxies.CurrentNode && _delayOverrideMode == mode)
					proxies = WithDelayOverride(proxies, _delayOverrideDelay);
				else
					_hasDelayOverride = false;
			}
			ProxyTrafficSample? traffic = UpdateTrafficLocked(totals);
			return new ProxySnapshot
			{
				Enabled = true,
				State = ProxyConnectionState.Connected,
				Client = clientKind,
				Endpoint = ProxyClientDiscovery.DescribeEndpoint(connection),
				Mode = mode,
				GroupName = proxies?.GroupName ?? current.GroupName,
				SelectedName = proxies?.SelectedName ?? current.SelectedName,
				CurrentNode = proxies?.CurrentNode ?? current.CurrentNode,
				CurrentDelayMs = proxies is null ? current.CurrentDelayMs : proxies.DelayMs,
				Nodes = proxies?.Nodes ?? current.Nodes,
				DownloadBytesPerSecond = traffic?.DownloadBytesPerSecond ?? current.DownloadBytesPerSecond,
				UploadBytesPerSecond = traffic?.UploadBytesPerSecond ?? current.UploadBytesPerSecond,
				DownloadSamples = traffic.HasValue ? _downloadSamples.ToArray() : current.DownloadSamples,
				UploadSamples = traffic.HasValue ? _uploadSamples.ToArray() : current.UploadSamples,
				SystemProxyEnabled = systemEnabled,
				SystemProxyServer = systemServer
			};
		}
	}

	private Task<ProxyProxies> ReadProxiesAsync(ProxyConnection connection, ProxyMode mode, CancellationToken cancellationToken) =>
		ProxyHttpTransport.SendAsync(_http, connection, HttpMethod.Get, "/proxies", null, 2800, cancellationToken, (status, body) =>
		{
			RequireSuccess(status);
			return ProxyApiParser.ParseProxies(body, mode);
		});

	private static ProxyProxies WithDelayOverride(ProxyProxies proxies, int? delay) => proxies with
	{
		DelayMs = delay,
		Nodes = proxies.Nodes.Select(node => node.Name == proxies.CurrentNode ? node with { DelayMs = delay } : node).ToArray()
	};

	private async Task RefreshAfterActionAsync(
		ProxyConnection active,
		int revision,
		CancellationToken cancellationToken)
	{
		ProxySnapshot snapshot = await FetchStateUnderGateAsync(
			active, revision, cancellationToken, fullProxies: true, resetTraffic: false,
			Snapshot.Client).ConfigureAwait(false);
		PublishSnapshot(revision, snapshot);
	}

	private async Task<(double At, long Up, long Down)?> ReadTrafficAsync(ProxyConnection connection, CancellationToken cancellationToken)
	{
		try
		{
			return await ProxyHttpTransport.SendAsync<(double, long, long)?>(_http, connection, HttpMethod.Get,
				"/connections", null, 1500, cancellationToken, static (status, body) =>
				{
					if (IsUnauthorized(status)) throw new ProxyUnauthorizedException();
					if (!IsSuccess(status) || !ProxyApiParser.TryParseTraffic(body.Span, out long up, out long down)) return null;
					// Timestamp the counters here, before a potentially slow /proxies response.
					return (Environment.TickCount64 / 1000.0, up, down);
				}).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return null;
		}
		catch (TimeoutException)
		{
			return null;
		}
	}

	private ProxyTrafficSample? UpdateTrafficLocked((double At, long Up, long Down)? totals)
	{
		ProxyTrafficSample sample = default;
		if (totals is { } counters && !_traffic.TryRecord(counters.At, counters.Up, counters.Down, out sample)) return null;
		if (sample.Reset)
		{
			_downloadSamples.Clear();
			_uploadSamples.Clear();
		}
		PushSampleLocked((float)sample.DownloadBytesPerSecond, (float)sample.UploadBytesPerSecond);
		return sample;
	}

	private void PushSampleLocked(float download, float upload)
	{
		_downloadSamples.Enqueue(Math.Max(0f, download));
		_uploadSamples.Enqueue(Math.Max(0f, upload));
		while (_downloadSamples.Count > MaxSamples)
			_downloadSamples.Dequeue();
		while (_uploadSamples.Count > MaxSamples)
			_uploadSamples.Dequeue();
	}

	private void ResetTrafficLocked()
	{
		_traffic = new ProxyTrafficTracker();
		_downloadSamples.Clear();
		_uploadSamples.Clear();
		_hasDelayOverride = false;
		_delayOverrideDelay = null;
	}

	private bool BeginAction(
		bool delayTesting,
		out int revision,
		out CancellationToken cancellationToken,
		out ProxyConnection? active,
		out ProxySnapshot current)
	{
		lock (_sync)
		{
			revision = _revision;
			cancellationToken = _loopCts?.Token ?? CancellationToken.None;
			active = _active;
			current = _snapshot;
			if (_disposed || !_enabled || _snapshot.Busy
				|| _snapshot.State != ProxyConnectionState.Connected || active is null)
				return false;
			_snapshot = _snapshot with
			{
				Busy = true,
				DelayTesting = delayTesting,
				ActionState = ProxyActionState.None
			};
			current = _snapshot;
		}
		NotifyChanged();
		return true;
	}

	private void EndAction(int revision)
	{
		bool changed = false;
		lock (_sync)
		{
			if (revision != _revision || !_snapshot.Busy)
				return;
			_snapshot = _snapshot with { Busy = false, DelayTesting = false };
			changed = true;
		}
		if (changed)
			NotifyChanged();
	}

	private bool IsActive(int revision, ProxyConnection? active)
	{
		lock (_sync)
			return revision == _revision && active is not null && ReferenceEquals(_active, active);
	}

	private void SetActionFailure(int revision, ProxyActionState state)
	{
		bool changed = false;
		lock (_sync)
		{
			if (revision != _revision)
				return;
			_snapshot = _snapshot with { ActionState = state };
			changed = true;
		}
		if (changed)
			NotifyChanged();
	}

	private void ApplyDelayResult(int revision, string nodeName, int? delay, ProxyActionState state)
	{
		bool changed = false;
		lock (_sync)
		{
			if (revision != _revision)
				return;
			ProxyNodeInfo[] nodes = _snapshot.Nodes.Select(node =>
				string.Equals(node.Name, nodeName, StringComparison.Ordinal)
					? node with { DelayMs = delay }
					: node).ToArray();
			_hasDelayOverride = true;
			_delayOverrideGroup = _snapshot.GroupName;
			_delayOverrideNode = nodeName;
			_delayOverrideMode = _snapshot.Mode;
			_delayOverrideDelay = delay;
			_snapshot = _snapshot with
			{
				CurrentDelayMs = delay,
				Nodes = nodes,
				ActionState = state
			};
			changed = true;
		}
		if (changed)
			NotifyChanged();
	}

	private void ClearActive(int revision, ProxyConnection active, ProxyConnectionState state)
	{
		ProxyClientKind client;
		string endpoint = ProxyClientDiscovery.DescribeEndpoint(active);
		lock (_sync)
		{
			if (revision != _revision || !ReferenceEquals(_active, active))
				return;
			_active = null;
			client = _snapshot.Client;
			_snapshot = _snapshot with { ActionState = ProxyActionState.None };
		}
		PublishFailure(revision, state, client, endpoint);
	}

	private void PublishFailure(int revision, ProxyConnectionState state, ProxyClientKind client, string endpoint)
	{
		PublishSnapshot(revision, new ProxySnapshot
		{
			Enabled = true,
			State = state,
			Client = client,
			Endpoint = endpoint,
			DownloadBytesPerSecond = 0.0,
			UploadBytesPerSecond = 0.0
		});
	}

	private void PublishSnapshot(int revision, ProxySnapshot snapshot)
	{
		bool changed = false;
		lock (_sync)
		{
			if (revision != _revision || ReferenceEquals(snapshot, _snapshot))
				return;
			ProxySnapshot next = snapshot with
			{
				Enabled = true,
				Busy = _snapshot.Busy,
				DelayTesting = _snapshot.DelayTesting,
				ActionState = _snapshot.ActionState
			};
			_snapshot = next;
			changed = true;
		}
		if (changed)
			NotifyChanged();
	}

	private async Task<ProxyHttpResponse> SendAsync(
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? body,
		int timeoutMs,
		CancellationToken cancellationToken)
	{
		try
		{
			return await ProxyHttpTransport.SendAsync(
				_http, connection, method, path, body, timeoutMs, cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			throw new TimeoutException("Proxy controller timed out.");
		}
	}

	private static void RequireSuccess(int status)
	{
		if (IsUnauthorized(status))
			throw new ProxyUnauthorizedException();
		if (!IsSuccess(status))
			throw new HttpRequestException($"Proxy controller returned HTTP {status}.");
	}

	private static bool IsSuccess(int statusCode) => statusCode is >= 200 and < 300;

	private static bool IsUnauthorized(int statusCode) => statusCode is 401 or 403;

	private void EnsureCurrent(int revision, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		lock (_sync)
		{
			if (revision != _revision)
				throw new OperationCanceledException(cancellationToken);
		}
	}

	private void NotifyChanged()
	{
		try
		{
			Changed?.Invoke();
		}
		catch (Exception)
		{
		}
	}

	private static (bool Enabled, string Server) ReadSystemProxy()
	{
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
				@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
			if (key is null)
				return (false, "");
			object? enabledValue = key.GetValue("ProxyEnable");
			bool enabled = enabledValue is not null && Convert.ToInt32(enabledValue) != 0;
			string server = key.GetValue("ProxyServer") as string ?? "";
			return (enabled, server);
		}
		catch (Exception)
		{
			return (false, "");
		}
	}

	public void Dispose()
	{
		CancellationTokenSource? cancellation;
		lock (_sync)
		{
			if (_disposed)
				return;
			_disposed = true;
			_revision++;
			_active = null;
			_snapshot = ProxySnapshot.Disabled;
			cancellation = _loopCts;
			_loopCts = null;
			cancellation?.Cancel();
		}
		cancellation?.Dispose();
		_http.Dispose();
	}

	private sealed class ProxyUnauthorizedException : Exception;
}
