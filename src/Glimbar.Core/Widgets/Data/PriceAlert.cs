using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.Widgets.Data;

public sealed record PriceAlert
{
	public string Symbol { get; set; }

	public bool Above { get; set; }

	public double Level { get; set; }

	public PriceAlert(string symbol, bool above, double level)
	{
		Symbol = symbol;
		Above = above;
		Level = level;
	}

	public static (IReadOnlyList<PriceAlert> Alerts, string Symbols) Parse(string expression)
	{
		var alerts = new List<PriceAlert>();
		var symbols = new List<string>();
		foreach (string token in expression.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			int comparison = token.IndexOfAny(['>', '<']);
			if (comparison <= 0)
			{
				symbols.Add(token.ToUpperInvariant());
				continue;
			}
			string symbol = token[..comparison].ToUpperInvariant();
			symbols.Add(symbol);
			if (double.TryParse(token.AsSpan(comparison + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double level) && level > 0)
			{
				alerts.Add(new PriceAlert(symbol, token[comparison] == '>', level));
			}
		}
		return (alerts, string.Join(", ", symbols));
	}

	public bool Matches(Quote quote) => string.Equals(StripExchangeSuffix(quote.Symbol),
		StripExchangeSuffix(Symbol), StringComparison.OrdinalIgnoreCase);

	public bool IsTriggered(Quote quote) =>
		Matches(quote)
		&& (Above ? quote.Price >= Level : quote.Price <= Level);

	public static string StripExchangeSuffix(string symbol) =>
		symbol.EndsWith("=X", StringComparison.OrdinalIgnoreCase) ? symbol[..^2] : symbol;

	public string Describe(Quote quote)
	{
		return $"{StripExchangeSuffix(quote.Symbol)} is {(Above ? "above" : "below")} {CryptoQuoteSource.FormatPrice(Level)}: now {CryptoQuoteSource.FormatPrice(quote.Price)}";
	}

	public void Deconstruct(out string symbol, out bool above, out double level)
	{
		symbol = Symbol;
		above = Above;
		level = Level;
	}
}
