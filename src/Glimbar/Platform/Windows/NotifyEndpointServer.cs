using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Windows;

internal sealed class NotifyEndpointServer : IDisposable
{
	public const int DefaultPort = 47823;

	private const int MaxNotificationBytes = 4096;

	private const int MaxAgentBytes = 4 * 1024 * 1024;

	private readonly ConcurrentDictionary<int, int?> _agentProcessIds = new ConcurrentDictionary<int, int?>();

	private const int MaxRequests = 4;

	private readonly SemaphoreSlim _requestSlots = new(MaxRequests, MaxRequests);

	private HttpListener? _listener;

	private int _port;

	public event Action<NotifyRequest>? NotificationRequested;

	public event Action<TilePayload>? TileReceived;

	public event Action<string>? ShelfPathReceived;

	public event Action<AgentKind, string, int?, string?>? AgentHookReceived;

	public event Action<string, string, IReadOnlyDictionary<string, string>, int?>? CustomAgentHookReceived;

	public bool NotifyEndpointEnabled { get; set; } = true;

	public bool AgentsEnabled { get; set; }

	private const int CompactAgentThreshold = 64 * 1024;

	private const int MaxStringBytes = 8192;

	public Func<string, bool>? IsCustomAgentConfigured { get; set; }

	private static ReadOnlySpan<byte> Utf8Bom => "\ufeff"u8;

	public bool IsListening()
	{
		return _listener?.IsListening ?? false;
	}

	public void StartListening(int port = DefaultPort)
	{
		if (_listener != null && _port == port)
		{
			return;
		}
		StopListening();
		_port = port;
		var listener = new HttpListener();
		try
		{
			listener.Prefixes.Add($"http://127.0.0.1:{port}/");
			listener.Start();
			_listener = listener;
			_ = Task.Run(() => AcceptRequestsAsync(listener));
			AppLogger.Log($"Notify endpoint on http://127.0.0.1:{port}/notify");
		}
		catch (Exception exception) when (exception is HttpListenerException or ArgumentException or InvalidOperationException)
		{
			AppLogger.Log($"Notify endpoint unavailable on port {port}: {exception.Message}");
			CloseListener(listener);
		}
	}

	public void StopListening()
	{
		if (Interlocked.Exchange(ref _listener, null) is { } listener)
			CloseListener(listener);
	}

	private static void CloseListener(HttpListener listener)
	{
		try
		{
			if (listener.IsListening)
				listener.Stop();
			listener.Close();
		}
		catch (ObjectDisposedException)
		{
			return;
		}
		catch (HttpListenerException error)
		{
			AppLogger.Log($"Notify endpoint shutdown failed ({error.ErrorCode}): {error.Message}");
			listener.Abort();
		}
	}

	private async Task AcceptRequestsAsync(HttpListener listener)
	{
		while (listener.IsListening)
		{
			HttpListenerContext context;
			try
			{
				context = await listener.GetContextAsync();
			}
			catch (ObjectDisposedException)
			{
				return;
			}
			catch (HttpListenerException error)
			{
				if (ReferenceEquals(_listener, listener) && listener.IsListening)
					AppLogger.Log($"Notify endpoint stopped accepting requests ({error.ErrorCode}): {error.Message}");
				return;
			}

			if (!_requestSlots.Wait(0))
			{
				TryWriteResponse(context.Response, 429, "busy");
				continue;
			}

			_ = Task.Run(() =>
			{
				try { HandleRequest(context); }
				finally { _requestSlots.Release(); }
			});
		}
	}

	private void HandleRequest(HttpListenerContext context)
	{
		var request = context.Request;
		var response = context.Response;
		try
		{
			if (request.Headers["Origin"] != null || request.Headers["Sec-Fetch-Mode"] != null)
			{
				TryWriteResponse(response, 403, "browsers are not allowed to notify");
				return;
			}

			string? path = request.Url?.AbsolutePath;
			if (path == "/agent")
			{
				HandleAgentRequest(request, response);
				return;
			}
			if (!NotifyEndpointEnabled || path is not ("/notify" or "/tile" or "/shelf"))
			{
				TryWriteResponse(response, 404, "use /notify?title=..&body=.., /tile?id=..&title=..&value=.. or /shelf?path=..");
				return;
			}

			string? json = null;
			if (request.HasEntityBody && request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
			{
				if (request.ContentLength64 is < 0 or > MaxNotificationBytes)
				{
					TryWriteResponse(response, 413, "body too large");
					return;
				}
				using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
				var buffer = new char[MaxNotificationBytes];
				json = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
			}

			string? error = DispatchNotification(path, json is null ? request.QueryString : null, json);
			TryWriteResponse(response, error is null ? 200 : 400, error ?? "ok");
		}
		catch (HttpListenerException error) when (IsDisconnect(error))
		{
			response.Abort();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notify request failed: " + exception.Message);
			TryWriteResponse(response, 500, "error");
		}
	}

	private static Dictionary<string, string> ReadQueryFields(NameValueCollection query)
	{
		var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (string? key in query.AllKeys)
		{
			if (key is not null)
				fields[key] = query[key] ?? "";
		}
		return fields;
	}

	internal string? DispatchNotification(string path, NameValueCollection? query, string? json)
	{
		// A JSON body replaces all query fields for the request.
		var fields = json is null && query is not null ? ReadQueryFields(query) : new Dictionary<string, string>();
		switch (path)
		{
			case "/shelf":
				string shelfPath = json is null ? fields.GetValueOrDefault("path", "") : ReadShelfPath(json);
				if (!Path.IsPathFullyQualified(shelfPath) || (!File.Exists(shelfPath) && !Directory.Exists(shelfPath)))
					return "path must be a full path to an existing file";
				ShelfPathReceived?.Invoke(Path.GetFullPath(shelfPath));
				break;
			case "/tile":
				var tile = json is null ? TilePayload.FromFields(fields) : TilePayload.FromJson(json);
				if (tile is null)
					return "id plus title or value required";
				TileReceived?.Invoke(tile);
				break;
			case "/notify":
				var notification = json is null ? NotifyRequest.FromFields(fields) : NotifyRequest.ParseJson(json);
				if (notification is null)
					return "title or body required";
				NotificationRequested?.Invoke(notification);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(path));
		}
		return null;
	}

	private void HandleAgentRequest(HttpListenerRequest request, HttpListenerResponse response)
	{
		if (!AgentsEnabled)
		{
			TryWriteResponse(response, 204);
			return;
		}
		string? sourceName = request.QueryString["source"]?.ToLowerInvariant();
		AgentKind? agentKind;
		if (sourceName == "claude")
		{
			agentKind = AgentKind.Claude;
		}
		else if (sourceName == "codex")
		{
			agentKind = AgentKind.Codex;
		}
		else if (sourceName == "antigravity")
		{
			agentKind = AgentKind.Antigravity;
		}
		else if (sourceName == "omp")
		{
			agentKind = AgentKind.OhMyPi;
		}
		else if (sourceName == "deepseek")
		{
			agentKind = AgentKind.DeepSeekHarness;
		}
		else if (sourceName == "opencode")
		{
			agentKind = AgentKind.OpenCode;
		}
		else if (sourceName == "zcode")
		{
			agentKind = AgentKind.ZCode;
		}
		else if (sourceName == "pi")
		{
			agentKind = AgentKind.Pi;
		}
		else if (sourceName == "kiki")
		{
			agentKind = AgentKind.Kiki;
		}
		else if (sourceName == "gemini")
		{
			agentKind = AgentKind.Gemini;
		}
		else if (sourceName == "copilot")
		{
			agentKind = AgentKind.Copilot;
		}
		else if (sourceName == "qwen")
		{
			agentKind = AgentKind.QwenCode;
		}
		else if (sourceName == "kimicode")
		{
			agentKind = AgentKind.KimiCode;
		}
		else
		{
			agentKind = ((!(sourceName == "custom")) ? ((AgentKind?)null) : new AgentKind?(AgentKind.Custom));
		}
		if (!agentKind.HasValue)
		{
			TryWriteResponse(response, 400, "source=claude|codex|antigravity|omp|deepseek|opencode|zcode|pi|kiki|gemini|copilot|qwen|kimicode|custom");
			return;
		}
		string agentName = request.QueryString["name"] ?? "";
		string? eventName = agentKind == AgentKind.Copilot ? request.QueryString["event"] : null;
		if (agentKind == AgentKind.Custom && !AgentNotifier.IsValidName(agentName))
		{
			TryWriteResponse(response, 400, "source=custom needs name=<the name added in Glimbar>");
			return;
		}
		if (request.ContentLength64 > MaxAgentBytes)
		{
			TryWriteResponse(response, 204);
			return;
		}
		string? payload = ReadAgentBody(request);
		if (payload == null)
		{
			TryWriteResponse(response, 204);
			return;
		}
		if (payload.Length == 0)
		{
			payload = request.QueryString["json"] ?? "";
		}
		int? agentProcessId = null;
		if (AgentProcessDetector.FindLoopbackClientProcessId(request.RemoteEndPoint, _port) is int ownerProcessId)
		{
			if (!_agentProcessIds.TryGetValue(ownerProcessId, out agentProcessId))
			{
				agentProcessId = AgentProcessDetector.FindAgentProcessId(ownerProcessId);
				if (_agentProcessIds.Count > 64)
				{
					_agentProcessIds.Clear();
				}
				_agentProcessIds[ownerProcessId] = agentProcessId;
			}
		}
		if (Environment.GetEnvironmentVariable("GLIMBAR_AGENT_DEBUG") == "1")
		{
			AppLogger.Log($"Agent connection from {request.RemoteEndPoint}: owner {AgentProcessDetector.FindLoopbackClientProcessId(request.RemoteEndPoint, _port)?.ToString() ?? "none"}, agent {agentProcessId?.ToString() ?? "none"}");
		}
		if (agentKind == AgentKind.Custom)
		{
			Func<string, bool>? isConfigured = IsCustomAgentConfigured;
			if (!TryWriteResponse(response, (isConfigured != null && isConfigured(agentName.Trim())) ? 202 : 204))
				return;
			var queryFields = ReadQueryFields(request.QueryString);
			CustomAgentHookReceived?.Invoke(agentName.Trim(), payload, queryFields, agentProcessId);
		}
		else
		{
			if (!TryWriteResponse(response, 204))
				return;
			AgentHookReceived?.Invoke(agentKind.Value, payload, agentProcessId, eventName);
		}
	}

	private static string ReadShelfPath(string json)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(json);
		JsonElement value;
		return (jsonDocument.RootElement.ValueKind == JsonValueKind.Object && jsonDocument.RootElement.TryGetProperty("path", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "") : "";
	}

	private static string? ReadAgentBody(HttpListenerRequest request)
	{
		long declaredLength = request.ContentLength64;
		int initialCapacity = declaredLength > 0L
			? (int)Math.Min(MaxAgentBytes + 1L, Math.Max(1024L, declaredLength))
			: CompactAgentThreshold;
		byte[] buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
		try
		{
			int length = 0;
			Stream requestBody = request.InputStream;
			while (true)
			{
				if (length == buffer.Length)
				{
					int expandedLength = (int)Math.Min(MaxAgentBytes + 1L, (long)length * 2L);
					if (expandedLength <= length)
					{
						return null;
					}
					byte[] previousBuffer = buffer;
					byte[] expandedBuffer = ArrayPool<byte>.Shared.Rent(expandedLength);
					buffer = expandedBuffer;
					previousBuffer.AsSpan(0, length).CopyTo(buffer);
					ArrayPool<byte>.Shared.Return(previousBuffer);
				}
				int bytesRead = requestBody.Read(buffer, length, buffer.Length - length);
				if (bytesRead <= 0)
				{
					break;
				}
				length += bytesRead;
				if ((long)length > MaxAgentBytes)
				{
					return null;
				}
			}
			int bomLength = (((ReadOnlySpan<byte>)buffer.AsSpan(0, length)).StartsWith(Utf8Bom) ? Utf8Bom.Length : 0);
			Memory<byte> payload = buffer.AsMemory(bomLength, length - bomLength);
			if (payload.Length <= CompactAgentThreshold)
			{
				return Encoding.UTF8.GetString(payload.Span);
			}
			return CompactAgentJson(payload) ?? Encoding.UTF8.GetString(payload.Span);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private static string? CompactAgentJson(ReadOnlyMemory<byte> payload)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(payload);
			ArrayBufferWriter<byte> arrayBufferWriter = new ArrayBufferWriter<byte>(Math.Min(payload.Length, CompactAgentThreshold));
			using (Utf8JsonWriter utf8JsonWriter = new Utf8JsonWriter(arrayBufferWriter))
			{
				WriteCompactJson(jsonDocument.RootElement, utf8JsonWriter);
			}
			return Encoding.UTF8.GetString(arrayBufferWriter.WrittenSpan);
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
		{
			return null;
		}
	}

	private static void WriteCompactJson(JsonElement element, Utf8JsonWriter writer)
	{
		switch (element.ValueKind)
		{
			case JsonValueKind.Object:
				writer.WriteStartObject();
				foreach (JsonProperty property in element.EnumerateObject())
				{
					writer.WritePropertyName(property.Name);
					WriteCompactJson(property.Value, writer);
				}
				writer.WriteEndObject();
				break;
			case JsonValueKind.Array:
				writer.WriteStartArray();
				foreach (JsonElement child in element.EnumerateArray())
				{
					WriteCompactJson(child, writer);
				}
				writer.WriteEndArray();
				break;
			case JsonValueKind.String:
				{
					ReadOnlySpan<byte> rawUtf8Value = JsonMarshal.GetRawUtf8Value(element);
					if (rawUtf8Value.Length <= MaxStringBytes + 2)
					{
						writer.WriteRawValue(rawUtf8Value, skipInputValidation: true);
						break;
					}
					ReadOnlySpan<byte> stringBytes = rawUtf8Value.Slice(1, rawUtf8Value.Length - 1 - 1);
					int prefixLength = FindJsonStringBoundary(stringBytes, MaxStringBytes);
					byte[] quotedPrefix = new byte[prefixLength + 2];
					quotedPrefix[0] = (quotedPrefix[^1] = 34);
					stringBytes.Slice(0, prefixLength).CopyTo(quotedPrefix.AsSpan(1));
					writer.WriteRawValue(quotedPrefix);
					break;
				}
			default:
				element.WriteTo(writer);
				break;
		}
	}

	private static int FindJsonStringBoundary(ReadOnlySpan<byte> utf8, int maxBytes)
	{
		int boundary = Math.Min(utf8.Length, maxBytes);
		while (boundary > 0 && boundary < utf8.Length && (utf8[boundary] & 0xC0) == 128)
		{
			boundary--;
		}
		for (int distance = 1; distance <= 6 && boundary - distance >= 0; distance++)
		{
			int escapeStart = boundary - distance;
			if (utf8[escapeStart] != 92)
			{
				continue;
			}
			int backslashCount;
			for (backslashCount = 1; escapeStart - backslashCount >= 0 && utf8[escapeStart - backslashCount] == 92; backslashCount++)
			{
			}
			if (backslashCount % 2 == 1)
			{
				bool unicodeEscape = escapeStart + 1 < boundary && utf8[escapeStart + 1] == 117;
				if (escapeStart + (unicodeEscape ? 6 : 2) > boundary)
				{
					boundary = escapeStart;
				}
				else if (unicodeEscape && distance == 6 && IsHighSurrogatePrefix(utf8.Slice(escapeStart + 2, 2)))
				{
					boundary = escapeStart;
				}
			}
			break;
		}
		return boundary;
	}

	private static bool IsHighSurrogatePrefix(ReadOnlySpan<byte> utf8)
	{
		return utf8[0] is (byte)'D' or (byte)'d'
			&& utf8[1] is (byte)'8' or (byte)'9' or (byte)'A' or (byte)'B' or (byte)'a' or (byte)'b';
	}

	private static bool IsDisconnect(HttpListenerException error)
	{
		// HTTP.sys can report a closed connection or a pending operation cancelled by Stop.
		return error.ErrorCode is 64 or 109 or 995 or 1229 or 1236;
	}

	private static bool TryWriteResponse(HttpListenerResponse response, int statusCode, string? text = null)
	{
		try
		{
			using (response)
			{
				response.StatusCode = statusCode;
				if (text is null)
				{
					response.ContentLength64 = 0;
				}
				else
				{
					byte[] bytes = Encoding.UTF8.GetBytes(text + "\n");
					response.ContentType = "text/plain";
					response.ContentLength64 = bytes.Length;
					response.OutputStream.Write(bytes);
				}
			}
			return true;
		}
		catch (ObjectDisposedException)
		{
			return false;
		}
		catch (HttpListenerException error) when (IsDisconnect(error))
		{
			return false;
		}
		catch (Exception error)
		{
			AppLogger.Log($"Notify endpoint could not send HTTP {statusCode}: {error.Message}");
			return false;
		}
	}

	public void Dispose() => StopListening();
}
