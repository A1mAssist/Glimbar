using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Glimbar.Core.Widgets.Data;

public static class CryptoQuoteSource
{
	public record struct CryptoQuoteSourceValue(IReadOnlyList<string> Crypto, IReadOnlyList<string> Yahoo);

	private static readonly Dictionary<string, string> _cryptoAliases = new(StringComparer.OrdinalIgnoreCase)
	{
		["BTC"] = "bitcoin",
		["ETH"] = "ethereum",
		["SOL"] = "solana",
		["BNB"] = "binancecoin",
		["XRP"] = "ripple",
		["ADA"] = "cardano",
		["DOGE"] = "dogecoin",
		["LTC"] = "litecoin",
		["DOT"] = "polkadot",
		["AVAX"] = "avalanche-2",
		["LINK"] = "chainlink",
		["MATIC"] = "matic-network",
		["TON"] = "the-open-network",
		["TRX"] = "tron",
		["USDT"] = "tether"
	};

	public static CryptoQuoteSourceValue ParseSymbols(string symbols)
	{
		var crypto = new List<string>();
		var yahoo = new List<string>();
		foreach (string token in symbols.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			string symbol = token.ToUpperInvariant();
			if (_cryptoAliases.ContainsKey(symbol))
			{
				if (!crypto.Contains(symbol))
				{
					crypto.Add(symbol);
				}
				continue;
			}
			if (symbol.Length == 6 && symbol.All(char.IsLetter))
			{
				symbol += "=X";
			}
			if (!yahoo.Contains(symbol))
			{
				yahoo.Add(symbol);
			}
		}
		return new CryptoQuoteSourceValue(crypto, yahoo);
	}

	public static string ResolveAlias(string symbol) => _cryptoAliases[symbol];

	public static Quote? ParseChartQuote(string json)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			JsonElement meta = document.RootElement.GetProperty("chart").GetProperty("result")[0].GetProperty("meta");
			if (ReadNumber(meta, "regularMarketPrice") is not double price)
			{
				return null;
			}
			string symbol = PriceAlert.StripExchangeSuffix(meta.GetProperty("symbol").GetString() ?? "");
			double change = ReadNumber(meta, "regularMarketChangePercent") ?? ChangeFromPreviousClose(meta, price);
			return new Quote(symbol, price, change);
		}
		catch (Exception exception) when (exception is JsonException or KeyNotFoundException
			or IndexOutOfRangeException or InvalidOperationException or FormatException)
		{
			return null;
		}
	}

	private static double ChangeFromPreviousClose(JsonElement meta, double price)
	{
		return ReadNumber(meta, "chartPreviousClose") is double previous && previous > 0
			? (price - previous) / previous * 100.0
			: 0.0;
	}

	public static IReadOnlyList<Quote> ParseQuickQuotes(string json, IReadOnlyList<string> symbols)
	{
		var quotes = new List<Quote>();
		try
		{
			using JsonDocument document = JsonDocument.Parse(json);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return quotes;
			}
			foreach (string symbol in symbols)
			{
				if (!_cryptoAliases.TryGetValue(symbol, out string? alias)
					|| !root.TryGetProperty(alias, out JsonElement entry)
					|| entry.ValueKind != JsonValueKind.Object
					|| ReadNumber(entry, "usd") is not double price)
				{
					continue;
				}
				quotes.Add(new Quote(symbol.ToUpperInvariant(), price, ReadNumber(entry, "usd_24h_change") ?? 0));
			}
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			return quotes;
		}
		return quotes;
	}

	private static double? ReadNumber(JsonElement entry, string property)
	{
		return entry.TryGetProperty(property, out JsonElement element) && element.ValueKind == JsonValueKind.Number
			&& element.TryGetDouble(out double value) && double.IsFinite(value) ? value : null;
	}

	public static string FormatPrice(double price)
	{
		string format = Math.Abs(price) switch
		{
			>= 1000 => "N0",
			>= 10 => "N2",
			_ => "0.0000"
		};
		return price.ToString(format, CultureInfo.InvariantCulture);
	}
}
