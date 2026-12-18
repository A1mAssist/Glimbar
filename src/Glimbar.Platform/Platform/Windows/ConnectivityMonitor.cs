using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Platform.Windows;

internal sealed class ConnectivityMonitor : IDisposable
{
	public const string DefaultHost = "1.1.1.1";
	private const int TimeoutMilliseconds = 1500;
	private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(2);

	private readonly Lock _gate = new();
	private readonly ITimer _timer;
	private readonly Ping _ping = new();
	private readonly Func<string, int, Task<(IPStatus Status, long RoundtripTime)>> _sendPingAsync;
	private volatile string _host = DefaultHost;
	private volatile PingStats _stats = PingStats.Empty;
	private int _hostVersion;
	private bool _enabled;
	private bool _sampling;
	private bool _disposed;

	public ConnectivityMonitor() : this(TimeProvider.System, null) { }

	internal ConnectivityMonitor(TimeProvider clock, Func<string, int, Task<(IPStatus Status, long RoundtripTime)>>? sendPingAsync)
	{
		_sendPingAsync = sendPingAsync ?? SendPingAsync;
		_timer = clock.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
	}

	public event Action? PingStatsChanged;

	public PingStats PingStats => _stats;

	[AllowNull]
	public string Host
	{
		get => _host;
		set
		{
			string host = string.IsNullOrWhiteSpace(value) ? DefaultHost : value.Trim();
			lock (_gate)
			{
				if (host == _host)
					return;
				_host = host;
				_hostVersion++;
				_stats = PingStats.Empty;
			}
		}
	}

	public bool IsEnabled
	{
		get { lock (_gate) return _enabled; }
		set
		{
			lock (_gate)
			{
				if (_disposed || _enabled == value)
					return;
				_enabled = value;
				_timer.Change(value ? TimeSpan.Zero : Timeout.InfiniteTimeSpan,
					value ? SampleInterval : Timeout.InfiniteTimeSpan);
			}
		}
	}

	private void OnTimer(object? state) => _ = SampleAsync();

	private async Task<(IPStatus, long)> SendPingAsync(string host, int timeoutMilliseconds)
	{
		PingReply reply = await _ping.SendPingAsync(host, timeoutMilliseconds).ConfigureAwait(false);
		return (reply.Status, reply.RoundtripTime);
	}

	private async Task<double?> MeasureLatencyAsync(string host)
	{
		try
		{
			var reply = await _sendPingAsync(host, TimeoutMilliseconds).ConfigureAwait(false);
			return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
		}
		catch (Exception error) when (error is PingException or InvalidOperationException or ArgumentException)
		{
			return null;
		}
	}

	internal async Task SampleAsync()
	{
		string host;
		int version;
		lock (_gate)
		{
			if (!_enabled || _sampling)
				return;
			_sampling = true;
			host = _host;
			version = _hostVersion;
		}

		try
		{
			double? latency = await MeasureLatencyAsync(host).ConfigureAwait(false);
			lock (_gate)
			{
				// Switching away and back starts a new history even if the host name matches.
				if (_disposed || version != _hostVersion)
					return;
				_stats = _stats.WithSample(latency);
			}
		}
		finally
		{
			lock (_gate) _sampling = false;
		}
		PingStatsChanged?.Invoke();
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
				return;
			_disposed = true;
			_enabled = false;
		}
		_timer.Dispose();
		_ping.Dispose();
	}
}
