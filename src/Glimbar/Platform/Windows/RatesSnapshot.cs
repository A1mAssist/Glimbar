using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Platform.Windows;

public sealed record RatesSnapshot(string Base, IReadOnlyList<RateLine> Lines, DateOnly? Day, string Note = "")
{
	public static readonly RatesSnapshot Empty = new("USD", [], null);

	public double? GetExchangeRate(string from, string to)
	{
		if (from == to) return 1;
		double? source = RateFor(from);
		return source > 0 ? RateFor(to) / source : null;
	}

	private double? RateFor(string code) => code == Base ? 1 : Lines.FirstOrDefault(line => line.Code == code)?.Rate;
}
