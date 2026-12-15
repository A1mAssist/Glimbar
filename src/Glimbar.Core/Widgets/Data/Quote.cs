namespace Glimbar.Core.Widgets.Data;

public sealed record Quote
{
	public string Symbol { get; set; }

	public double Price { get; set; }

	public double ChangePercent { get; set; }

	public Quote(string symbol, double price, double changePercent)
	{
		Symbol = symbol;
		Price = price;
		ChangePercent = changePercent;
	}

	public void Deconstruct(out string symbol, out double price, out double changePercent)
	{
		symbol = Symbol;
		price = Price;
		changePercent = ChangePercent;
	}
}
