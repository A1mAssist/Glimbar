namespace Glimbar.Core.Formatting;

public record struct CalcResult(bool Ok, double Value, string Text)
{
	public static CalcResult Error(string message) => new(false, double.NaN, message);
}
