using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Core.Agents.Activity;

public sealed class PassTicketClient(HttpClient httpClient, Uri baseUri) : IDeckPassStore
{
	private const int MaxResponseBytes = 16_384;

	public const string DeckPassHeaderName = "X-Glimbar";

	public const string DeckPassHeaderValue = "deck-pass";

	public async Task<string?> GetTicket(CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "v1/ticket"));
		var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
		return response is (HttpStatusCode.OK, var body) ? ReadJsonString(body, "ticket") : null;
	}

	public async Task<DeckPassAnswer?> RequestPass(string storeKey, string subject, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "v1/pass"))
		{
			Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string>
			{
				["store"] = storeKey,
				["key"] = subject
			}), Encoding.UTF8, "application/json")
		};
		var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
		return response switch
		{
			(HttpStatusCode.OK, var body) when ReadJsonString(body, "pass") is string pass => new DeckPassAnswer(pass, false),
			(HttpStatusCode.Forbidden, var body) when ReadJsonString(body, "error") == "not-owned" => new DeckPassAnswer(null, true),
			_ => null
		};
	}

	private async Task<(HttpStatusCode Status, string Body)?> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		request.Headers.TryAddWithoutValidation(DeckPassHeaderName, DeckPassHeaderValue);
		try
		{
			using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
			if (response.Content.Headers.ContentLength > MaxResponseBytes)
			{
				return null;
			}
			string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
			return body.Length > MaxResponseBytes ? null : (response.StatusCode, body);
		}
		catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
		{
			if (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			return null;
		}
	}

	private static string? ReadJsonString(string json, string property)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			JsonElement value;
			return (jsonDocument.RootElement.ValueKind == JsonValueKind.Object && jsonDocument.RootElement.TryGetProperty(property, out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
