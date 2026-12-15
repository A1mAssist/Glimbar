using System;
using System.Threading;
using Glimbar.App;
using Glimbar.Services;
using Windows.Networking.Connectivity;

namespace Glimbar.Platform.Windows;

internal sealed class NetworkStatusMonitor : IDisposable
{
	private const int EthernetType = 6;

	private const int WifiType = 71;

	private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30L);

	private readonly ITimer _timer;
	private readonly Func<NetworkSnapshot> _read;
	private readonly bool _subscribed;
	private volatile bool _disposed;

	private volatile object _snapshot = new NetworkSnapshot(NetworkKind.None, 0);

	public event Action? NetworkChanged;

	public NetworkSnapshot Snapshot => (NetworkSnapshot)_snapshot;

	public NetworkStatusMonitor() : this(TimeProvider.System, ReadSnapshot)
	{
		try
		{
			NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
			_subscribed = true;
		}
		catch
		{
			_timer.Dispose();
			throw;
		}
	}

	internal NetworkStatusMonitor(TimeProvider clock, Func<NetworkSnapshot> read)
	{
		_read = read;
		_timer = clock.CreateTimer(_ => RefreshStatus(), null, TimeSpan.Zero, PollInterval);
	}

	private void OnNetworkStatusChanged(object sender)
	{
		RefreshStatus();
	}

	private void RefreshStatus()
	{
		if (_disposed) return;
		NetworkSnapshot networkSnapshot;
		try
		{
			networkSnapshot = _read();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Network status: " + exception.Message);
			return;
		}
		if (!_disposed && networkSnapshot != Snapshot)
		{
			_snapshot = networkSnapshot;
			NetworkChanged?.Invoke();
		}
	}

	private static NetworkSnapshot ReadSnapshot()
	{
		ConnectionProfile internetConnectionProfile = NetworkInformation.GetInternetConnectionProfile();
		if ((object)internetConnectionProfile == null || internetConnectionProfile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.None)
		{
			return new NetworkSnapshot(NetworkKind.None, 0);
		}
		if (internetConnectionProfile.IsWlanConnectionProfile)
		{
			return new NetworkSnapshot(NetworkKind.Wifi, internetConnectionProfile.GetSignalBars().GetValueOrDefault());
		}
		return internetConnectionProfile.NetworkAdapter?.IanaInterfaceType switch
		{
			EthernetType => new NetworkSnapshot(NetworkKind.Ethernet, 0),
			WifiType => new NetworkSnapshot(NetworkKind.Wifi, internetConnectionProfile.GetSignalBars().GetValueOrDefault()),
			_ => new NetworkSnapshot(NetworkKind.Other, 0),
		};
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_timer.Dispose();
		if (_subscribed) NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
	}
}
