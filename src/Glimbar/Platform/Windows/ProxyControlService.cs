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
	private readonly SemaphoreSlim _transportGate = new(1, 1);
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
	private int _refreshRequested;
	private long _lastProxiesAtMs;
	private long _lastSystemProxyAtMs;
	private bool _systemProxyEnabled;
	private string _systemProxyServer = "";
	private bool _hasDelayOverride;
	private string _delayOverrideGroup = "";
	private string _delayOverrideNode = "";
	private ProxyMode _delayOverrideMode;
	private int? _delayOverrideDelay;

	public event Action? Changed;

	public ProxyControlService()
	{
		SocketsHttpHandler handler = new()
		{
			UseProxy = false,
			AllowAutoRedirect = false,
			ConnectTimeout = TimeSpan.FromMilliseconds(1200),
			PooledConnectionLifetime = TimeSpan.FromMinutes(2)
		};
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
			Interlocked.Exchange(ref _refreshRequested, 0);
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

	public void RequestRefresh()
	{
		Interlocked.Exchange(ref _refreshRequested, 1);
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
			Interlocked.Exchange(ref _refreshRequested, 0);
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
			while (!cancellationToken.IsCancellationRequested)
			{
				ProxyConnection? active;
				lock (_sync)
					active = revision == _revision ? _active : null;

				if (active is not null)
				{
					try
					{
						await PollActiveAsync(active, revision, cancellationToken).ConfigureAwait(false);
						await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
						continue;
					}
					catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
					{
						break;
					}
					catch (ProxyUnauthorizedException)
					{
						ClearActive(revision, active, ProxyConnectionState.Unauthorized);
						await Task.Delay(350, cancellationToken).ConfigureAwait(false);
						continue;
					}
					catch (Exception)
					{
						ClearActive(revision, active, ProxyConnectionState.Unavailable);
						await Task.Delay(1200, cancellationToken).ConfigureAwait(false);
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

				IReadOnlyList<ProxyConnection> candidates = ProxyClientDiscovery.Discover(address, secret);
				if (candidates.Count == 0)
				{
					PublishFailure(revision, ProxyConnectionState.NoClient, ProxyClientKind.None, "");
					await Task.Delay(3000, cancellationToken).ConfigureAwait(false);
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
					await Task.Delay(250, cancellationToken).ConfigureAwait(false);
					continue;
				}

				PublishFailure(revision,
					unauthorized ? ProxyConnectionState.Unauthorized : ProxyConnectionState.Unavailable,
					lastClient, lastEndpoint);
				await Task.Delay(unauthorized ? 1200 : 3000, cancellationToken).ConfigureAwait(false);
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
			RequireSuccess(version);
			ProxySnapshot snapshot = await FetchStateUnderGateAsync(
				connection, revision, cancellationToken, fullProxies: true, resetTraffic: true, kind).ConfigureAwait(false);
			_lastProxiesAtMs = Environment.TickCount64;
			return snapshot;
		}
		finally
		{
			_transportGate.Release();
		}
	}

	private async Task PollActiveAsync(
		ProxyConnection active,
		int revision,
		CancellationToken cancellationToken)
	{
		await _transportGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			EnsureCurrent(revision, cancellationToken);
			ProxySnapshot current = Snapshot;
			long now = Environment.TickCount64;
			bool fetchProxies = current.Nodes.Count == 0
				|| now - _lastProxiesAtMs >= 5000
				|| Volatile.Read(ref _refreshRequested) != 0;
			ProxySnapshot snapshot = await FetchStateUnderGateAsync(
				active, revision, cancellationToken, fetchProxies, resetTraffic: false,
				current.Client, forceModeRefresh: true).ConfigureAwait(false);
			if (fetchProxies)
				Interlocked.Exchange(ref _refreshRequested, 0);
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
		bool forceModeRefresh = false)
	{
		if (resetTraffic)
		{
			lock (_sync)
				ResetTrafficLocked();
		}
		ProxySnapshot current = Snapshot;
		ProxyHttpResponse configResponse = await SendAsync(connection, HttpMethod.Get, "/configs", null, 1800, cancellationToken)
			.ConfigureAwait(false);
		ProxyMode mode = current.Mode;
		if (TryUseResponse(configResponse))
		{
			if (ProxyApiParser.TryParseMode(configResponse.Body, out ProxyMode parsedMode))
				mode = parsedMode;
			else if (!current.Enabled || current.State != ProxyConnectionState.Connected || resetTraffic)
				RequireSuccess(configResponse);
		}
		else
		{
			RequireSuccess(configResponse);
		}
		if (forceModeRefresh && mode != current.Mode)
			fullProxies = true;

		bool needProxies = fullProxies || resetTraffic || current.Nodes.Count == 0 || mode != current.Mode;
		ProxyHttpResponse? connections = await SendOptionalAsync(
			connection, HttpMethod.Get, "/connections", null, 1500, cancellationToken).ConfigureAwait(false);

		ProxyProxies proxies;
		if (needProxies)
		{
			ProxyHttpResponse proxyResponse = await SendAsync(
				connection, HttpMethod.Get, "/proxies", null, 2800, cancellationToken).ConfigureAwait(false);
			RequireSuccess(proxyResponse);
			proxies = ProxyApiParser.ParseProxies(proxyResponse.Body, mode);
			_lastProxiesAtMs = Environment.TickCount64;
		}
		else
		{
			proxies = new(mode, current.GroupName, current.SelectedName, current.CurrentNode,
				current.CurrentDelayMs, current.Nodes);
		}

		ProxyTrafficSample traffic = UpdateTraffic(connections);
		lock (_sync)
		{
			if (_hasDelayOverride)
			{
				if (_delayOverrideGroup == proxies.GroupName
					&& _delayOverrideNode == proxies.CurrentNode
					&& _delayOverrideMode == mode)
				{
					int? overrideDelay = _delayOverrideDelay;
					proxies = proxies with
					{
						DelayMs = overrideDelay,
						Nodes = proxies.Nodes.Select(node =>
							string.Equals(node.Name, proxies.CurrentNode, StringComparison.Ordinal)
								? node with { DelayMs = overrideDelay }
								: node).ToArray()
					};
				}
				else
				{
					_hasDelayOverride = false;
				}
			}
		}
		long now = Environment.TickCount64;
		bool readSystemProxy = resetTraffic || _lastSystemProxyAtMs == 0 || now - _lastSystemProxyAtMs >= 2000;
		bool systemEnabled;
		string systemServer;
		lock (_sync)
		{
			if (readSystemProxy)
			{
				(_systemProxyEnabled, _systemProxyServer) = ReadSystemProxy();
				_lastSystemProxyAtMs = now;
			}
			systemEnabled = _systemProxyEnabled;
			systemServer = _systemProxyServer;
		}
		float[] downSamples;
		float[] upSamples;
		lock (_sync)
		{
			downSamples = _downloadSamples.ToArray();
			upSamples = _uploadSamples.ToArray();
		}
		EnsureCurrent(revision, cancellationToken);
		return new ProxySnapshot
		{
			Enabled = true,
			State = ProxyConnectionState.Connected,
			Client = clientKind,
			Endpoint = ProxyClientDiscovery.DescribeEndpoint(connection),
			Mode = mode,
			GroupName = proxies.GroupName,
			SelectedName = proxies.SelectedName,
			CurrentNode = proxies.CurrentNode,
			CurrentDelayMs = proxies.DelayMs,
			Nodes = proxies.Nodes,
			DownloadBytesPerSecond = traffic.DownloadBytesPerSecond,
			UploadBytesPerSecond = traffic.UploadBytesPerSecond,
			DownloadSamples = downSamples,
			UploadSamples = upSamples,
			SystemProxyEnabled = systemEnabled,
			SystemProxyServer = systemServer
		};
	}

	private async Task RefreshAfterActionAsync(
		ProxyConnection active,
		int revision,
		CancellationToken cancellationToken)
	{
		ProxySnapshot snapshot = await FetchStateUnderGateAsync(
			active, revision, cancellationToken, fullProxies: true, resetTraffic: false,
			Snapshot.Client, forceModeRefresh: true).ConfigureAwait(false);
		PublishSnapshot(revision, snapshot);
	}

	private ProxyTrafficSample UpdateTraffic(ProxyHttpResponse? connections)
	{
		if (connections is null || !TryUseResponse(connections)
			|| !ProxyApiParser.TryParseTraffic(connections.Body, out long upload, out long download))
		{
			lock (_sync)
			{
				PushSampleLocked(0f, 0f);
			}
			return new(0.0, 0.0, false);
		}
		lock (_sync)
		{
			ProxyTrafficSample sample = _traffic.Record(
				Environment.TickCount64 / 1000.0, upload, download);
			if (sample.Reset)
			{
				_downloadSamples.Clear();
				_uploadSamples.Clear();
			}
			PushSampleLocked((float)sample.DownloadBytesPerSecond, (float)sample.UploadBytesPerSecond);
			return sample;
		}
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
			if (revision != _revision)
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

	private async Task<ProxyHttpResponse?> SendOptionalAsync(
		ProxyConnection connection,
		HttpMethod method,
		string path,
		string? body,
		int timeoutMs,
		CancellationToken cancellationToken)
	{
		try
		{
			ProxyHttpResponse response = await SendAsync(
				connection, method, path, body, timeoutMs, cancellationToken).ConfigureAwait(false);
			if (IsUnauthorized(response.StatusCode))
				throw new ProxyUnauthorizedException();
			return IsSuccess(response.StatusCode) ? response : null;
		}
		catch (TimeoutException)
		{
			return null;
		}
	}

	private static void RequireSuccess(ProxyHttpResponse response)
	{
		if (IsUnauthorized(response.StatusCode))
			throw new ProxyUnauthorizedException();
		if (!IsSuccess(response.StatusCode))
			throw new HttpRequestException($"Proxy controller returned HTTP {response.StatusCode}.");
	}

	private static bool TryUseResponse(ProxyHttpResponse response)
	{
		if (IsUnauthorized(response.StatusCode))
			return false;
		return IsSuccess(response.StatusCode);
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
