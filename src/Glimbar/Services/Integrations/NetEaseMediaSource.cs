using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.NetEase;

namespace Glimbar.Services.Integrations;

internal sealed class NetEaseMediaSource : IDisposable
{
	public const string AppId = "cloudmusic.exe";

	private const string WindowClass = "OrpheusBrowserHost";
	private const uint WmHotkey = 0x0312;
	private const long MaxQueueBytes = 256L * 1024L * 1024L;
	private const int MaxArtworkBytes = 2 * 1024 * 1024;
	private const int MaxDetailBytes = 256 * 1024;

	private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
	private static readonly TimeSpan QueueLookupInterval = TimeSpan.FromSeconds(5);

	private readonly record struct FileStamp(long Length, long LastWriteTicks);
	private readonly record struct QueueStamps(FileStamp? PlayingList, FileStamp? FmPlay);
	private readonly record struct QueueReadResult(NetEaseTrackMetadata? Metadata, bool Unreadable);

	private readonly TimeProvider _clock;
	private readonly NetEaseElogReader _reader = new NetEaseElogReader();
	private readonly string _logPath;
	private readonly string _queueRoot;
	private readonly HttpClient _http;
	private readonly object _gate = new object();
	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private Task? _loopTask;
	private bool _started;
	private volatile bool _disposed;
	private string _lastError = "";
	private DateTimeOffset _lastErrorAt = DateTimeOffset.MinValue;
	private string _activeSupplementSongId = "";
	private QueueStamps _queueCheckedStamps;
	private string _queueCheckedSongId = "";
	private bool _queueChecked;
	private bool _queueCheckedUnreadable;
	private DateTimeOffset _lastQueueLookupAt = DateTimeOffset.MinValue;
	private string _queueMissedSongId = "";
	private int _detailAttempts;
	private DateTimeOffset _detailNextAttemptAt = DateTimeOffset.MinValue;
	private bool _detailInFlight;
	private string _detailInFlightSongId = "";
	private NetEaseTrackMetadata? _detailResult;

	public NetEaseMediaSource(TimeProvider clock)
	{
		_clock = clock;
		string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetEase", "CloudMusic");
		_logPath = Path.Combine(root, "cloudmusic.elog");
		_queueRoot = Path.Combine(root, "webdata", "file");
		SocketsHttpHandler handler = new SocketsHttpHandler
		{
			AllowAutoRedirect = false,
			AutomaticDecompression = DecompressionMethods.All
		};
		_http = new HttpClient(handler)
		{
			Timeout = TimeSpan.FromSeconds(5)
		};
		_http.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
	}

	public event Action? Changed;

	public void Start()
	{
		if (_started || _disposed)
		{
			return;
		}
		_started = true;
		_loopTask = Task.Run(() => RunAsync(_stop.Token));
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
		}
		_stop.Cancel();
		_http.Dispose();
		if (_loopTask is { IsCompleted: false } loop)
		{
			_ = loop.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
		}
		else
		{
			_stop.Dispose();
		}
	}

	public NetEasePlaybackSnapshot? GetSnapshot(DateTimeOffset now)
	{
		lock (_gate)
		{
			return _disposed ? null : _reader.Snapshot(now);
		}
	}

	public bool SendCommand(NetEaseMediaCommand command)
	{
		string name = command switch
		{
			NetEaseMediaCommand.TogglePlayPause => "play_pause_local",
			NetEaseMediaCommand.Next => "next_local",
			NetEaseMediaCommand.Previous => "prev_local",
			_ => ""
		};
		return name.Length != 0 && Native.PostCommand(name);
	}

	public async Task<byte[]?> ReadArtworkAsync(string url, CancellationToken token)
	{
		string? normalized = NetEaseMetadataParser.NormalizeArtworkUrl(url);
		if (normalized is null)
		{
			return null;
		}
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, normalized);
		using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaxArtworkBytes)
		{
			return null;
		}
		await using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
		return await ReadLimitedAsync(stream, MaxArtworkBytes, token).ConfigureAwait(false);
	}

	public static bool IsNetEaseAppId(string appId)
	{
		return appId.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase) ||
			appId.Contains("netease", StringComparison.OrdinalIgnoreCase);
	}

	private async Task RunAsync(CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			try
			{
				PollOnce();
			}
			catch (Exception exception)
			{
				LogThrottled(exception);
			}
			try
			{
				await Task.Delay(PollInterval, _clock, token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				return;
			}
		}
	}

	private void PollOnce()
	{
		int? processId = Native.FindProcessId();
		DateTimeOffset now = _clock.GetUtcNow();
		bool changed;
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			long revisionBefore = _reader.Revision;
			NetEasePlaybackSnapshot? before = _reader.Snapshot(now);
			_reader.Poll(_logPath, processId, now);
			if (_detailResult is { } detail)
			{
				_detailResult = null;
				if (detail.SongId == _reader.CurrentSongId)
				{
					_reader.ApplySupplement(detail);
				}
			}
			string currentSongId = _reader.CurrentSongId;
			if (currentSongId != _activeSupplementSongId)
			{
				ResetSupplementForSong(currentSongId);
			}
			if (currentSongId.Length != 0 && _reader.NeedsSupplement)
			{
				SupplementLocked(currentSongId, now);
			}
			NetEasePlaybackSnapshot? after = _reader.Snapshot(now);
			changed = (before is null) != (after is null) || (after is not null && revisionBefore != _reader.Revision);
		}
		if (changed)
		{
			try
			{
				Changed?.Invoke();
			}
			catch (Exception exception)
			{
				AppLogger.Log("NetEase media event: " + exception.Message);
			}
		}
	}

	private void ResetSupplementForSong(string songId)
	{
		_activeSupplementSongId = songId;
		_queueCheckedStamps = default;
		_queueCheckedSongId = songId;
		_queueChecked = false;
		_queueCheckedUnreadable = false;
		_lastQueueLookupAt = DateTimeOffset.MinValue;
		_queueMissedSongId = "";
		_detailAttempts = 0;
		_detailNextAttemptAt = DateTimeOffset.MinValue;
		_detailInFlight = false;
		_detailInFlightSongId = "";
		_detailResult = null;
	}

	private void SupplementLocked(string songId, DateTimeOffset now)
	{
		QueueStamps stamps = ReadQueueStamps();
		bool due = !_queueChecked || _queueCheckedSongId != songId ||
			now - _lastQueueLookupAt >= QueueLookupInterval;
		if (due && (!_queueChecked || _queueCheckedSongId != songId ||
			_queueCheckedStamps != stamps || _queueCheckedUnreadable))
		{
			_lastQueueLookupAt = now;
			_queueChecked = true;
			_queueCheckedSongId = songId;
			_queueCheckedStamps = stamps;
			QueueReadResult result = LookupQueues(songId);
			_queueCheckedUnreadable = result.Unreadable;
			if (result.Metadata is not null)
			{
				_reader.ApplySupplement(result.Metadata);
				_queueMissedSongId = "";
			}
			else
			{
				_queueMissedSongId = songId;
			}
		}
		if (_reader.NeedsSupplement && _queueMissedSongId == songId)
		{
			StartDetailLookupLocked(songId, now);
		}
	}

	private QueueStamps ReadQueueStamps()
	{
		return new QueueStamps(ReadStamp(Path.Combine(_queueRoot, "playingList")), ReadStamp(Path.Combine(_queueRoot, "fmPlay")));
	}

	private static FileStamp? ReadStamp(string path)
	{
		try
		{
			FileInfo info = new FileInfo(path);
			return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks) : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private QueueReadResult LookupQueues(string songId)
	{
		NetEaseTrackMetadata? partial = null;
		bool unreadable = false;
		if (LookupQueueFile(Path.Combine(_queueRoot, "playingList"), "list", songId, ref partial, ref unreadable) is { } complete)
		{
			return new QueueReadResult(complete, false);
		}
		if (LookupQueueFile(Path.Combine(_queueRoot, "fmPlay"), "queue", songId, ref partial, ref unreadable) is { } fmComplete)
		{
			return new QueueReadResult(fmComplete, false);
		}
		return new QueueReadResult(partial, unreadable);
	}

	private static NetEaseTrackMetadata? LookupQueueFile(
		string path, string key, string songId, ref NetEaseTrackMetadata? partial, ref bool unreadable)
	{
		try
		{
			FileInfo info = new FileInfo(path);
			if (!info.Exists)
			{
				return null;
			}
			if (info.Length > MaxQueueBytes)
			{
				return null;
			}
			byte[] bytes;
			using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.SequentialScan))
			{
				long length = stream.Length;
				if (length > MaxQueueBytes)
				{
					return null;
				}
				bytes = new byte[(int)length];
				stream.ReadExactly(bytes);
			}
			NetEaseQueueLookupResult result = NetEaseQueueLookup.Find(bytes, key, songId);
			if (result.Status == NetEaseQueueLookupStatus.Found && result.Metadata is not null)
			{
				if (result.Metadata.Duration > TimeSpan.Zero)
				{
					return result.Metadata;
				}
				partial ??= result.Metadata;
			}
			else if (result.Status == NetEaseQueueLookupStatus.Unreadable)
			{
				unreadable = true;
			}
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			unreadable = true;
		}
		return null;
	}

	private void StartDetailLookupLocked(string songId, DateTimeOffset now)
	{
		if (_detailInFlight || _detailAttempts >= 3 || now < _detailNextAttemptAt)
		{
			return;
		}
		_detailAttempts++;
		_detailInFlight = true;
		_detailInFlightSongId = songId;
		CancellationToken token = _stop.Token;
		_ = Task.Run(async () =>
		{
			NetEaseTrackMetadata? metadata = null;
			try
			{
				metadata = await FetchDetailAsync(songId, token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
			}
			catch (Exception exception)
			{
				AppLogger.Log("NetEase song detail: " + exception.Message);
			}
			DateTimeOffset completedAt = _clock.GetUtcNow();
			lock (_gate)
			{
				if (_disposed || !_detailInFlight || _detailInFlightSongId != songId)
				{
					return;
				}
				_detailInFlight = false;
				_detailInFlightSongId = "";
				if (metadata is not null)
				{
					_detailResult = metadata;
					_detailAttempts = 3;
				}
				else
				{
					TimeSpan delay = _detailAttempts <= 1 ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(60);
					_detailNextAttemptAt = completedAt + delay;
				}
			}
		});
	}

	private async Task<NetEaseTrackMetadata?> FetchDetailAsync(string songId, CancellationToken token)
	{
		if (!ulong.TryParse(songId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong numericId) || numericId == 0)
		{
			return null;
		}
		string url = "https://music.163.com/api/song/detail/?ids=%5B" + numericId.ToString(CultureInfo.InvariantCulture) + "%5D";
		using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
		using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaxDetailBytes)
		{
			return null;
		}
		await using Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
		byte[]? bytes = await ReadLimitedAsync(stream, MaxDetailBytes, token).ConfigureAwait(false);
		if (bytes is null)
		{
			return null;
		}
		using JsonDocument document = JsonDocument.Parse(bytes);
		return NetEaseMetadataParser.ParseSongDetail(document.RootElement, songId);
	}

	private static async Task<byte[]?> ReadLimitedAsync(Stream stream, int limit, CancellationToken token)
	{
		byte[] buffer = new byte[8192];
		using MemoryStream output = new MemoryStream();
		int read;
		while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) != 0)
		{
			if (output.Length + read > limit)
			{
				return null;
			}
			output.Write(buffer, 0, read);
		}
		return output.Length == 0 ? null : output.ToArray();
	}

	private void LogThrottled(Exception exception)
	{
		string message = exception.GetType().Name + ": " + exception.Message;
		DateTimeOffset now = _clock.GetUtcNow();
		if (message == _lastError && now - _lastErrorAt < TimeSpan.FromSeconds(30))
		{
			return;
		}
		_lastError = message;
		_lastErrorAt = now;
		AppLogger.Log("NetEase media: " + message);
	}

	private static class Native
	{
		[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern nint FindWindowW(string? className, string? windowName);

		[DllImport("user32.dll")]
		private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern ushort GlobalFindAtomW(string name);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);

		public static int? FindProcessId()
		{
			nint window = FindWindowW(WindowClass, null);
			if (window == 0 || GetWindowThreadProcessId(window, out uint processId) == 0 ||
				processId == 0 || processId > int.MaxValue)
			{
				return null;
			}
			return (int)processId;
		}

		public static bool PostCommand(string name)
		{
			nint window = FindWindowW(WindowClass, null);
			if (window == 0)
			{
				return false;
			}
			ushort atom = GlobalFindAtomW(name);
			if (atom == 0)
			{
				return false;
			}
			return PostMessageW(window, WmHotkey, atom, 0);
		}
	}
}
