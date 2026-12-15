using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Widgets.Data;

public static class TickerListParser
{
	public const int MaxTickers = 20;

	private static readonly char[] Separators = [',', ' ', ';', '\t', '\r', '\n'];

	// Existing entries may include alert thresholds. Only new symbols are validated and capped.
	public static IReadOnlyList<string> Parse(string text)
	{
		var symbols = new List<string>();
		foreach (string token in SplitSymbols(text))
		{
			string symbol = token.ToUpperInvariant();
			if (!ContainsSymbol(symbols, symbol))
			{
				symbols.Add(symbol);
			}
		}
		return symbols;
	}

	public static string Add(string existing, string additions)
	{
		List<string> symbols = Parse(existing).ToList();
		foreach (string token in SplitSymbols(additions))
		{
			if (symbols.Count >= MaxTickers)
			{
				break;
			}
			string symbol = token.ToUpperInvariant();
			if (IsValidSymbol(symbol) && !ContainsSymbol(symbols, symbol))
			{
				symbols.Add(symbol);
			}
		}
		return string.Join(", ", symbols);
	}

	public static string Remove(string existing, string symbol) =>
		string.Join(", ", Parse(existing).Where(entry => !string.Equals(entry, symbol, StringComparison.OrdinalIgnoreCase)));

	public static bool IsValidSymbol(string symbol) => TickerSymbolRegex.GetRegex().IsMatch(symbol.ToUpperInvariant());

	private static string[] SplitSymbols(string? text) =>
		(text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

	private static bool ContainsSymbol(List<string> symbols, string symbol)
	{
		string ticker = WithoutThreshold(symbol);
		return symbols.Any(entry => string.Equals(WithoutThreshold(entry), ticker, StringComparison.OrdinalIgnoreCase));
	}

	private static string WithoutThreshold(string symbol)
	{
		int comparison = symbol.IndexOfAny(['<', '>']);
		return comparison > 0 ? symbol[..comparison] : symbol;
	}
}
