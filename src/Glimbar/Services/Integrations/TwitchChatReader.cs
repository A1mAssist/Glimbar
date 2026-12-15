using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Integrations;
using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

internal sealed class TwitchChatReader : IDisposable
{
	public sealed class ChatRun(ChatPlatform platform)
	{
		public string Channel = "";

		public CancellationTokenSource? Cancellation;

		public int Generation;

		public ChatSource Source = ChatSource.CreateOff(platform);
	}

	public record struct ChatRunToken(int Generation, CancellationToken Token);

	private const int ChatCapacity = 200;

	private const int IdlePollSeconds = 60;

	private const int SlowPollThreshold = 15;

	private const int SlowPollSeconds = 180;

	private const int ReadBufferSize = 16384;

	private const int HtmlOverlapChars = 512;

	private const long MaxHtmlChars = 4194304L;

	private const int MaxRetrySeconds = 120;

	private const int MaxMessageBytes = 262144;

	private const int JoinTimeoutSeconds = 12;

	private const int MinPollMs = 1000;

	private const int MaxPollMs = 5000;

	private readonly object _syncRoot = new object();

	private readonly HttpClient _client;

	private readonly ChatRun _twitch = new ChatRun(ChatPlatform.Twitch);

	private readonly ChatRun _youTube = new ChatRun(ChatPlatform.YouTube);

	private ChatLog _log = ChatLog.Empty;

	private bool _disposed;

	public event Action? ChatChanged;

	public event Action<ChatMessage>? MessageReceived;

	public ChatLog ChatLog
	{
		get
		{
			lock (_syncRoot)
			{
				return _log;
			}
		}
	}

	public ChatSource TwitchSource
	{
		get
		{
			lock (_syncRoot)
			{
				return _twitch.Source;
			}
		}
	}

	public ChatSource YouTubeSource
	{
		get
		{
			lock (_syncRoot)
			{
				return _youTube.Source;
			}
		}
	}

	public TwitchChatReader()
	{
		HttpClientHandler handler = new HttpClientHandler
		{
			AutomaticDecompression = DecompressionMethods.All,
			UseCookies = false
		};
		_client = new HttpClient(handler)
		{
			Timeout = TimeSpan.FromSeconds(20L)
		};
		_client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36");
		_client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
		_client.DefaultRequestHeaders.Add("Cookie", "SOCS=CAI");
	}

	public void ConfigureChannels(string twitchChannel, string youTubeChannelOrVideo)
	{
		bool twitchChanged = UpdateChannel(_twitch, twitchChannel.Trim(), text =>
		{
			string? channel = TwitchIrcParser.ParseChannelName(text);
			return channel is null ? null : run => RunTwitchAsync(channel, run.Generation, run.Token);
		}, text => TwitchIrcParser.ParseChannelName(text) ?? text);
		bool youTubeChanged = UpdateChannel(_youTube, youTubeChannelOrVideo.Trim(), text =>
		{
			if (YouTubeChatParser.ParseChatTarget(text) is not YouTubeTarget target)
			{
				return null;
			}
			return run => RunYouTubeAsync(target, run.Generation, run.Token);
		}, text => text);
		if (twitchChanged || youTubeChanged)
		{
			NotifyChatChanged();
		}
	}

	private bool UpdateChannel(ChatRun run, string channel, Func<string, Func<ChatRunToken, Task>?> loopFor, Func<string, string> displayName)
	{
		CancellationTokenSource? previous;
		Func<ChatRunToken, Task>? loop;
		ChatRunToken token = default;
		lock (_syncRoot)
		{
			if (_disposed || channel == run.Channel)
			{
				return false;
			}
			run.Channel = channel;
			previous = run.Cancellation;
			run.Cancellation = null;
			int generation = ++run.Generation;
			ChatPlatform platform = run.Source.Platform;
			_log = _log.RemoveWhere(message => message.Platform == platform);
			loop = channel.Length == 0 ? null : loopFor(channel);
			run.Source = channel.Length == 0
				? ChatSource.CreateOff(platform)
				: loop is null
					? new ChatSource(platform, channel, ChatStatus.Invalid)
					: new ChatSource(platform, displayName(channel), ChatStatus.Connecting);
			if (loop is not null)
			{
				run.Cancellation = new CancellationTokenSource();
				token = new ChatRunToken(generation, run.Cancellation.Token);
			}
		}
		previous?.Cancel();
		previous?.Dispose();
		if (loop is not null)
		{
			_ = Task.Run(() => RunChatLoopAsync(loop, token));
		}
		return true;
	}

	private static async Task RunChatLoopAsync(Func<ChatRunToken, Task> loop, ChatRunToken runToken)
	{
		try
		{
			await loop(runToken);
		}
		catch (OperationCanceledException) when (runToken.Token.IsCancellationRequested)
		{
			return;
		}
		catch (Exception loopError)
		{
			AppLogger.Log("Chat reader stopped: " + loopError.Message);
		}
	}

	public void SeedDemoMessages(IEnumerable<ChatMessage> messages)
	{
		lock (_syncRoot)
		{
			foreach (ChatMessage message in messages)
			{
				_log = _log.AppendIfNew(message, ChatCapacity);
			}
			_twitch.Source = new ChatSource(ChatPlatform.Twitch, "glimbar", ChatStatus.Live, "");
			_youTube.Source = new ChatSource(ChatPlatform.YouTube, "@glimbar", ChatStatus.Live, "");
		}
		NotifyChatChanged();
	}

	public void AppendMessage(ChatMessage message)
	{
		lock (_syncRoot)
		{
			_log = _log.AppendIfNew(message, ChatCapacity);
		}
		NotifyChatChanged();
		try
		{
			MessageReceived?.Invoke(message);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Chat message handler: " + exception.Message);
		}
	}

	private static int RetryDelaySeconds(int failureCount)
	{
		return Math.Min(MaxRetrySeconds, 2 << Math.Min(failureCount, 6));
	}

	private async Task RunTwitchAsync(string channel, int generation, CancellationToken cancellationToken)
	{
		int failures = 0;
		while (!cancellationToken.IsCancellationRequested)
		{
			try
			{
				failures = ((!(await ReadTwitchChannelAsync(channel, generation, cancellationToken))) ? (failures + 1) : 0);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception twitchError)
			{
				if (failures++ == 0)
				{
					AppLogger.Log("Twitch chat: " + twitchError.Message);
				}
				UpdateSource(_twitch, generation, source => source with
				{
					Status = ChatStatus.Failed,
					Detail = GlimbarLocalization.Translate("Twitch cannot be reached.")
				});
			}
			try
			{
				await Task.Delay(TimeSpan.FromSeconds((failures == 0) ? 2 : RetryDelaySeconds(failures)), cancellationToken);
			}
			catch (OperationCanceledException)
			{
				break;
			}
		}
	}

	private async Task<bool> ReadTwitchChannelAsync(string channel, int generation, CancellationToken cancellationToken)
	{
		using ClientWebSocket clientWebSocket = new ClientWebSocket();
		clientWebSocket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30L);
		await clientWebSocket.ConnectAsync(new Uri("wss://irc-ws.chat.twitch.tv:443"), cancellationToken);
		foreach (string command in TwitchIrcParser.BuildJoinCommands(channel, Random.Shared.Next(10000, 99999)))
		{
			await SendTwitchLineAsync(clientWebSocket, command, cancellationToken);
		}
		bool joined = false;
		byte[] buffer = new byte[ReadBufferSize];
		using CancellationTokenSource joinTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		joinTimeout.CancelAfter(TimeSpan.FromSeconds(JoinTimeoutSeconds));
		while (!cancellationToken.IsCancellationRequested)
		{
			string? payload;
			try
			{
				payload = await ReceiveTwitchMessageAsync(clientWebSocket, buffer, joined ? cancellationToken : joinTimeout.Token);
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				UpdateSource(_twitch, generation, source => source with
				{
					Status = ChatStatus.Failed,
					Detail = GlimbarLocalization.Translate("That channel does not exist, or Twitch did not answer.")
				});
				return false;
			}
			if (payload == null)
			{
				return joined;
			}
			string[] lines = payload.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
			foreach (string line in lines)
			{
				TwitchLine parsed = TwitchIrcParser.ParseLine(line, DateTimeOffset.Now);
				switch (parsed.Kind)
				{
					case TwitchLineKind.Ping:
						await SendTwitchLineAsync(clientWebSocket, TwitchIrcParser.BuildPongReply(line), cancellationToken);
						break;
					case TwitchLineKind.Joined:
						if (!joined)
						{
							joined = true;
							AppLogger.Log("Twitch chat: joined #" + channel);
							UpdateSource(_twitch, generation, source => source with { Status = ChatStatus.Live, Detail = "" });
						}
						break;
					case TwitchLineKind.Message:
						{
							ChatMessage? message = parsed.Message;
							if (message is not null)
							{
								PublishMessage(_twitch, generation, message, true);
							}
							break;
						}
					case TwitchLineKind.Delete:
						RemoveMessages(_twitch, generation, (ChatMessage chatMessage) => chatMessage.Platform == ChatPlatform.Twitch && chatMessage.Id == parsed.Text);
						break;
					case TwitchLineKind.ClearUser:
						RemoveMessages(_twitch, generation, (ChatMessage chatMessage) => chatMessage.Platform == ChatPlatform.Twitch && chatMessage.Login == parsed.Text);
						break;
					case TwitchLineKind.ClearAll:
						RemoveMessages(_twitch, generation, (ChatMessage chatMessage) => chatMessage.Platform == ChatPlatform.Twitch);
						break;
					case TwitchLineKind.Notice:
						if (!joined)
						{
							UpdateSource(_twitch, generation, source => source with { Status = ChatStatus.Failed, Detail = parsed.Text });
						}
						break;
					case TwitchLineKind.Reconnect:
						return joined;
				}
			}
		}
		return joined;
	}

	private static Task SendTwitchLineAsync(ClientWebSocket socket, string line, CancellationToken cancellationToken)
	{
		return socket.SendAsync(Encoding.UTF8.GetBytes(line + "\r\n"), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
	}

	private static async Task<string?> ReceiveTwitchMessageAsync(ClientWebSocket socket, byte[] buffer, CancellationToken cancellationToken)
	{
		using MemoryStream memoryStream = new MemoryStream();
		WebSocketReceiveResult webSocketReceiveResult;
		do
		{
			webSocketReceiveResult = await socket.ReceiveAsync(buffer, cancellationToken);
			if (webSocketReceiveResult.MessageType == WebSocketMessageType.Close)
			{
				return null;
			}
			memoryStream.Write(buffer, 0, webSocketReceiveResult.Count);
			if (memoryStream.Length > MaxMessageBytes)
			{
				throw new InvalidOperationException("message too large for Twitch chat");
			}
		}
		while (!webSocketReceiveResult.EndOfMessage);
		return Encoding.UTF8.GetString(memoryStream.GetBuffer(), 0, (int)memoryStream.Length);
	}

	private async Task RunYouTubeAsync(YouTubeTarget target, int generation, CancellationToken cancellationToken)
	{
		int failures = 0;
		int idlePolls = 0;
		while (!cancellationToken.IsCancellationRequested)
		{
			int delaySeconds;
			try
			{
				bool slowPoll = idlePolls >= SlowPollThreshold;
				bool wasLive = await PollYouTubeAsync(target, generation, slowPoll ? GlimbarLocalization.Translate("not live right now, checking every few minutes") : "", cancellationToken);
				failures = 0;
				idlePolls = ((!wasLive) ? (idlePolls + 1) : 0);
				delaySeconds = idlePolls > SlowPollThreshold ? SlowPollSeconds : IdlePollSeconds;
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				break;
			}
			catch (Exception youTubeError)
			{
				if (failures++ == 0)
				{
					AppLogger.Log("YouTube chat: " + youTubeError.Message);
				}
				UpdateSource(_youTube, generation, source => source with
				{
					Status = ChatStatus.Failed,
					Detail = GlimbarLocalization.Translate("YouTube cannot be reached.")
				});
				delaySeconds = Math.Max(10, RetryDelaySeconds(failures));
			}
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
			}
			catch (OperationCanceledException)
			{
				break;
			}
		}
	}

	private async Task<bool> PollYouTubeAsync(YouTubeTarget target, int generation, string notLiveDetail, CancellationToken cancellationToken)
	{
		string? videoId = target.VideoId;
		if (videoId == null)
		{
			string? livePageUrl = target.LivePageUrl;
			videoId = livePageUrl is null ? null : await FindLiveVideoAsync(livePageUrl, cancellationToken);
			if (videoId == null)
			{
				UpdateSource(_youTube, generation, source => source with { Status = ChatStatus.NotLive, Detail = notLiveDetail });
				return false;
			}
		}
		YouTubeSession? youTubeSession = YouTubeChatParser.ParseInitialSession(await _client.GetStringAsync(YouTubeChatParser.BuildLiveChatUrl(videoId), cancellationToken), DateTimeOffset.Now);
		if (youTubeSession is null)
		{
			UpdateSource(_youTube, generation, source => source with
			{
				Status = ChatStatus.NotLive,
				Detail = GlimbarLocalization.Translate("This stream has no live chat.")
			});
			return false;
		}
		AppLogger.Log("YouTube chat: following " + videoId);
		UpdateSource(_youTube, generation, source => source with { Status = ChatStatus.Live, Detail = "" });
		foreach (ChatMessage initialMessage in youTubeSession.Messages)
		{
			PublishMessage(_youTube, generation, initialMessage, false);
		}
		string continuation = youTubeSession.Continuation;
		string requestUri = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?prettyPrint=false" + ((youTubeSession.ApiKey.Length > 0) ? ("&key=" + Uri.EscapeDataString(youTubeSession.ApiKey)) : "");
		while (!cancellationToken.IsCancellationRequested)
		{
			using StringContent content = new StringContent(YouTubeChatParser.BuildPollRequestJson(youTubeSession.ClientVersion, continuation), Encoding.UTF8, "application/json");
			using HttpResponseMessage httpResponseMessage = await _client.PostAsync(requestUri, content, cancellationToken);
			httpResponseMessage.EnsureSuccessStatusCode();
			YouTubePoll youTubePoll = YouTubeChatParser.ParsePollResponse(await httpResponseMessage.Content.ReadAsStringAsync(cancellationToken), DateTimeOffset.Now);
			foreach (ChatMessage newMessage in youTubePoll.Messages)
			{
				PublishMessage(_youTube, generation, newMessage, true);
			}
			if (youTubePoll.Deleted.Count > 0)
			{
				HashSet<string> deletedIds = youTubePoll.Deleted.ToHashSet();
				RemoveMessages(_youTube, generation, (ChatMessage message) => message.Platform == ChatPlatform.YouTube && deletedIds.Contains(message.Id));
			}
			if (youTubePoll.Continuation == null)
			{
				AppLogger.Log("YouTube chat: the stream ended");
				UpdateSource(_youTube, generation, source => source with { Status = ChatStatus.NotLive, Detail = "" });
				return true;
			}
			continuation = youTubePoll.Continuation;
			await Task.Delay(Math.Clamp(youTubePoll.TimeoutMs, MinPollMs, MaxPollMs), cancellationToken);
		}
		return true;
	}

	private async Task<string?> FindLiveVideoAsync(string url, CancellationToken cancellationToken)
	{
		using HttpResponseMessage response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		response.EnsureSuccessStatusCode();
		await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
		using StreamReader reader = new(stream, Encoding.UTF8);
		char[] buffer = new char[ReadBufferSize];
		StringBuilder window = new();
		long total = 0;
		while (total < MaxHtmlChars)
		{
			int read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
			if (read == 0)
			{
				break;
			}
			total += read;
			// Keep the tail so a video ID split across two reads is still visible.
			if (window.Length > HtmlOverlapChars)
			{
				window.Remove(0, window.Length - HtmlOverlapChars);
			}
			window.Append(buffer, 0, read);
			string html = window.ToString();
			string? videoId = YouTubeChatParser.ExtractCanonicalVideoId(html);
			if (videoId is not null || html.Contains("</head>", StringComparison.OrdinalIgnoreCase))
			{
				return videoId;
			}
		}
		return null;
	}

	private void PublishMessage(ChatRun run, int generation, ChatMessage message, bool notifySubscribers)
	{
		lock (_syncRoot)
		{
			if (generation != run.Generation)
			{
				return;
			}
			ChatLog chatLog = _log.AppendIfNew(message, ChatCapacity);
			if (ReferenceEquals(chatLog, _log))
			{
				return;
			}
			_log = chatLog;
		}
		NotifyChatChanged();
		if (!notifySubscribers)
		{
			return;
		}
		try
		{
			MessageReceived?.Invoke(message);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Chat message handler: " + exception.Message);
		}
	}

	private void RemoveMessages(ChatRun run, int generation, Func<ChatMessage, bool> predicate)
	{
		lock (_syncRoot)
		{
			if (generation != run.Generation)
			{
				return;
			}
			ChatLog chatLog = _log.RemoveWhere(predicate);
			if (ReferenceEquals(chatLog, _log))
			{
				return;
			}
			_log = chatLog;
		}
		NotifyChatChanged();
	}

	private void UpdateSource(ChatRun run, int generation, Func<ChatSource, ChatSource> update)
	{
		lock (_syncRoot)
		{
			if (generation != run.Generation)
			{
				return;
			}
			ChatSource updatedSource = update(run.Source);
			if (updatedSource == run.Source)
			{
				return;
			}
			run.Source = updatedSource;
		}
		NotifyChatChanged();
	}

	private void NotifyChatChanged()
	{
		try
		{
			ChatChanged?.Invoke();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Chat change handler: " + exception.Message);
		}
	}

	public static string FormatSourceStatus(ChatSource source)
	{
		string platformName = ((source.Platform == ChatPlatform.Twitch) ? "Twitch" : "YouTube");
		return source.Status switch
		{
			ChatStatus.Invalid => (source.Platform == ChatPlatform.Twitch) ? GlimbarLocalization.TranslateFormat("\"{0}\" is not a Twitch channel name.", source.Channel) : GlimbarLocalization.TranslateFormat("\"{0}\" is not a YouTube channel or video link.", source.Channel),
			ChatStatus.Connecting => GlimbarLocalization.TranslateFormat("{0}: connecting…", platformName),
			ChatStatus.Live => GlimbarLocalization.TranslateFormat("{0}: connected", platformName),
			ChatStatus.NotLive => (source.Detail.Length > 0) ? (platformName + ": " + source.Detail) : GlimbarLocalization.TranslateFormat("{0}: not live right now, checking every minute", platformName),
			ChatStatus.Failed => platformName + ": " + source.Detail,
			_ => "",
		};
	}

	public void Dispose()
	{
		CancellationTokenSource?[] sources;
		lock (_syncRoot)
		{
			_disposed = true;
			sources = [_twitch.Cancellation, _youTube.Cancellation];
			_twitch.Cancellation = (_youTube.Cancellation = null);
			_twitch.Generation++;
			_youTube.Generation++;
		}
		foreach (CancellationTokenSource? source in sources)
		{
			source?.Cancel();
			source?.Dispose();
		}
		_client.Dispose();
	}
}
