using System;
using System.Collections.Generic;

namespace Glimbar.Core.Proxy;

public enum ProxyClientKind
{
	None,
	ClashVergeRev,
	ClashParty,
	ClashNyanpasu,
	FlClash,
	Compatible
}

public enum ProxyConnectionState
{
	Disabled,
	NoClient,
	Connecting,
	Connected,
	Unauthorized,
	Unavailable
}

public enum ProxyMode
{
	Rule,
	Global,
	Direct
}

public enum ProxyActionState
{
	None,
	Failed,
	Unauthorized,
	DelayTimedOut
}

public enum ProxyTransport
{
	Http,
	NamedPipe
}

public sealed record ProxyConnection(
	ProxyClientKind Client,
	ProxyTransport Transport,
	string Address,
	string Secret = "");

public sealed record ProxyNodeInfo(
	string Name,
	int? DelayMs,
	bool IsGroup,
	bool IsCurrent);

public sealed record ProxySnapshot
{
	public bool Enabled { get; init; }
	public ProxyConnectionState State { get; init; }
	public ProxyClientKind Client { get; init; }
	public string Endpoint { get; init; } = "";
	public ProxyMode Mode { get; init; }
	public string GroupName { get; init; } = "";
	public string SelectedName { get; init; } = "";
	public string CurrentNode { get; init; } = "";
	public int? CurrentDelayMs { get; init; }
	public IReadOnlyList<ProxyNodeInfo> Nodes { get; init; } = Array.Empty<ProxyNodeInfo>();
	public double DownloadBytesPerSecond { get; init; }
	public double UploadBytesPerSecond { get; init; }
	public IReadOnlyList<float> DownloadSamples { get; init; } = Array.Empty<float>();
	public IReadOnlyList<float> UploadSamples { get; init; } = Array.Empty<float>();
	public bool SystemProxyEnabled { get; init; }
	public string SystemProxyServer { get; init; } = "";
	public ProxyActionState ActionState { get; init; }
	public bool Busy { get; init; }
	public bool DelayTesting { get; init; }

	public static ProxySnapshot Disabled { get; } = new()
	{
		State = ProxyConnectionState.Disabled
	};

	public bool IsConnected => State == ProxyConnectionState.Connected;
}

public readonly record struct ProxyTrafficSample(
	double DownloadBytesPerSecond,
	double UploadBytesPerSecond,
	bool Reset);

public sealed class ProxyTrafficTracker
{
	private bool _hasSample;
	private double _lastTime;
	private long _lastUpload;
	private long _lastDownload;

	public ProxyTrafficSample Record(double timeSeconds, long uploadTotal, long downloadTotal)
	{
		if (!_hasSample)
		{
			_hasSample = true;
			_lastTime = timeSeconds;
			_lastUpload = uploadTotal;
			_lastDownload = downloadTotal;
			return new(0.0, 0.0, false);
		}

		double elapsed = timeSeconds - _lastTime;
		if (uploadTotal < _lastUpload || downloadTotal < _lastDownload)
		{
			_lastTime = timeSeconds;
			_lastUpload = uploadTotal;
			_lastDownload = downloadTotal;
			return new(0.0, 0.0, true);
		}
		if (elapsed < 0.2)
		{
			return new(0.0, 0.0, false);
		}

		double download = (downloadTotal - _lastDownload) / elapsed;
		double upload = (uploadTotal - _lastUpload) / elapsed;
		_lastTime = timeSeconds;
		_lastUpload = uploadTotal;
		_lastDownload = downloadTotal;
		return new(Math.Max(0.0, download), Math.Max(0.0, upload), false);
	}
}
