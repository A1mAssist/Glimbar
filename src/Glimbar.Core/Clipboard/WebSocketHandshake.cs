using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Glimbar.Core.Clipboard;

public static class WebSocketHandshake
{
	public record struct WebSocketHandshakeValue(string? Challenge, string? Salt);

	public const int EventSubscriptionMask = 68;

	public static string ComputeAuthenticationResponse(string password, string salt, string challenge)
	{
		string secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
		return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
	}

	public static string BuildIdentifyMessage(string? authentication)
	{
		string authField = authentication is null ? "" : $",\"authentication\":\"{authentication}\"";
		return $"{{\"op\":1,\"d\":{{\"rpcVersion\":1,\"eventSubscriptions\":{EventSubscriptionMask}{authField}}}}}";
	}

	public static string BuildRequestMessage(string requestType, string requestId)
	{
		return $"{{\"op\":6,\"d\":{{\"requestType\":\"{requestType}\",\"requestId\":\"{requestId}\"}}}}";
	}

	public static WebSocketHandshakeValue? ParseHello(string messageJson)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(messageJson);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.GetProperty("op").GetInt32() != 0)
			{
				return null;
			}
			if (!rootElement.GetProperty("d").TryGetProperty("authentication", out var value))
			{
				return new WebSocketHandshakeValue(null, null);
			}
			return new WebSocketHandshakeValue(value.GetProperty("challenge").GetString(), value.GetProperty("salt").GetString());
		}
		catch (JsonException)
		{
			return null;
		}
	}

	public static bool IsIdentifiedMessage(string messageJson)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(messageJson);
			return jsonDocument.RootElement.GetProperty("op").GetInt32() == 2;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	public static ObsState ApplyObsMessage(ObsState state, string messageJson, double nowSeconds)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(messageJson);
			JsonElement rootElement = jsonDocument.RootElement;
			int operation = rootElement.GetProperty("op").GetInt32();
			JsonElement payload = rootElement.GetProperty("d");
			return operation switch
			{
				5 => ApplyEvent(state, payload, nowSeconds),
				7 => ApplyResponse(state, payload, nowSeconds),
				_ => state,
			};
		}
		catch (Exception exception) when (exception is JsonException || exception is KeyNotFoundException || exception is InvalidOperationException)
		{
			return state;
		}
	}

	private static ObsState ApplyEvent(ObsState state, JsonElement eventData, double nowSeconds)
	{
		string? eventType = eventData.GetProperty("eventType").GetString();
		JsonElement details = eventData.GetProperty("eventData");
		switch (eventType)
		{
			case "RecordStateChanged":
				bool recording = details.GetProperty("outputActive").GetBoolean();
				return state with
				{
					Recording = recording,
					RecordingSince = recording && !state.Recording ? nowSeconds : state.RecordingSince
				};
			case "StreamStateChanged":
				bool streaming = details.GetProperty("outputActive").GetBoolean();
				return state with
				{
					Streaming = streaming,
					StreamingSince = streaming && !state.Streaming ? nowSeconds : state.StreamingSince
				};
			case "CurrentProgramSceneChanged":
				return state with { Scene = details.GetProperty("sceneName").GetString() ?? "" };
			default:
				return state;
		}
	}

	private static ObsState ApplyResponse(ObsState state, JsonElement responseData, double nowSeconds)
	{
		if (!responseData.TryGetProperty("responseData", out var details))
		{
			return state;
		}
		string? requestType = responseData.GetProperty("requestType").GetString();
		switch (requestType)
		{
			case "GetRecordStatus":
				bool recording = details.GetProperty("outputActive").GetBoolean();
				double recordingSince = nowSeconds - details.GetProperty("outputDuration").GetDouble() / 1000.0;
				return state with
				{
					Recording = recording,
					RecordingSince = recording ? recordingSince : state.RecordingSince
				};
			case "GetStreamStatus":
				bool streaming = details.GetProperty("outputActive").GetBoolean();
				double streamingSince = nowSeconds - details.GetProperty("outputDuration").GetDouble() / 1000.0;
				return state with
				{
					Streaming = streaming,
					StreamingSince = streaming ? streamingSince : state.StreamingSince
				};
			case "GetCurrentProgramScene":
				return state with { Scene = details.GetProperty("currentProgramSceneName").GetString() ?? "" };
			default:
				return state;
		}
	}
}
