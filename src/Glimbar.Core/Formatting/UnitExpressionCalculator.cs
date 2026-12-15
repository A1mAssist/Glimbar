using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Formatting;

public static class UnitExpressionCalculator
{
	private sealed class ExpressionParser(string expression)
	{
		private readonly string _expression = expression;

		private int _index;

		public double ParseExpression()
		{
			double total = ParseTerm();
			while (true)
			{
				if (TryConsumeSymbol('+'))
				{
					total += ParseTerm();
					continue;
				}
				if (!TryConsumeSymbol('-') && !TryConsumeSymbol('−'))
				{
					break;
				}
				total -= ParseTerm();
			}
			return total;
		}

		private double ParseTerm()
		{
			double product = ParsePower();
			while (true)
			{
				if (TryConsumeSymbol('*') || TryConsumeSymbol('×') || TryConsumeSymbol('x'))
				{
					product *= ParsePower();
					continue;
				}
				if (!TryConsumeSymbol('/') && !TryConsumeSymbol('÷'))
				{
					break;
				}
				double divisor = ParsePower();
				if (divisor == 0.0)
				{
					throw new FormatException("Can't divide by zero");
				}
				product /= divisor;
			}
			return product;
		}

		private double ParsePower()
		{
			double basis = ParseUnary();
			if (!TryConsumeSymbol('^'))
			{
				return basis;
			}
			return Math.Pow(basis, ParsePower());
		}

		private double ParseUnary()
		{
			if (TryConsumeSymbol('-') || TryConsumeSymbol('−'))
			{
				return 0.0 - ParseUnary();
			}
			if (TryConsumeSymbol('+'))
			{
				return ParseUnary();
			}
			double value = ParsePrimary();
			if (!TryConsumeSymbol('%'))
			{
				return value;
			}
			return value / 100.0;
		}

		private double ParsePrimary()
		{
			if (TryConsumeSymbol('('))
			{
				double result = ParseExpression();
				if (!TryConsumeSymbol(')'))
				{
					throw new FormatException("A bracket is not closed");
				}
				return result;
			}
			SkipWhitespace();
			int start = _index;
			if (TryConsumeKeyword("pi"))
			{
				return Math.PI;
			}
			if (TryConsumeKeyword("sqrt"))
			{
				double radicand = ParsePrimary();
				if (!(radicand >= 0.0))
				{
					throw new FormatException("No square root of a negative number");
				}
				return Math.Sqrt(radicand);
			}
			while (_index < _expression.Length && (char.IsDigit(_expression[_index]) || _expression[_index] == '.' || (_expression[_index] == ',' && _index + 1 < _expression.Length && char.IsDigit(_expression[_index + 1]))))
			{
				_index++;
			}
			if (_index == start)
			{
				string message;
				if (_index >= _expression.Length)
				{
					message = "Something is missing at the end";
				}
				else
				{
					message = $"Unexpected \"{_expression[_index]}\"";
				}
				throw new FormatException(message);
			}
			string literal = _expression.Substring(start, _index - start).Replace(",", "");
			if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
			{
				throw new FormatException("\"" + literal + "\" is not a number");
			}
			return number;
		}

		private bool TryConsumeKeyword(string keyword)
		{
			if (string.Compare(_expression, _index, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) != 0)
			{
				return false;
			}
			_index += keyword.Length;
			return true;
		}

		private bool TryConsumeSymbol(char symbol)
		{
			SkipWhitespace();
			if (_index >= _expression.Length || _expression[_index] != symbol)
			{
				return false;
			}
			_index++;
			return true;
		}

		private void SkipWhitespace()
		{
			while (_index < _expression.Length && char.IsWhiteSpace(_expression[_index]))
			{
				_index++;
			}
		}

		public void RequireEndOfInput()
		{
			SkipWhitespace();
			if (_index < _expression.Length)
			{
				throw new FormatException($"Unexpected \"{_expression[_index]}\"");
			}
		}
	}

	private static readonly Dictionary<string, (string Kind, double Factor)> s_unitFactors = new Dictionary<string, (string, double)>(StringComparer.OrdinalIgnoreCase)
	{
		["mm"] = ("length", 0.001),
		["cm"] = ("length", 0.01),
		["m"] = ("length", 1.0),
		["km"] = ("length", 1000.0),
		["in"] = ("length", 0.0254),
		["inch"] = ("length", 0.0254),
		["ft"] = ("length", 0.3048),
		["yd"] = ("length", 0.9144),
		["mi"] = ("length", 1609.344),
		["g"] = ("mass", 1.0),
		["kg"] = ("mass", 1000.0),
		["mg"] = ("mass", 0.001),
		["lb"] = ("mass", 453.59237),
		["oz"] = ("mass", 28.349523125),
		["ml"] = ("volume", 0.001),
		["l"] = ("volume", 1.0),
		["gal"] = ("volume", 3.785411784),
		["cup"] = ("volume", 0.2365882365),
		["s"] = ("time", 1.0),
		["sec"] = ("time", 1.0),
		["min"] = ("time", 60.0),
		["h"] = ("time", 3600.0),
		["hr"] = ("time", 3600.0),
		["day"] = ("time", 86400.0),
		["days"] = ("time", 86400.0),
		["kb"] = ("data", 1000.0),
		["mb"] = ("data", 1000000.0),
		["gb"] = ("data", 1000000000.0),
		["tb"] = ("data", 1000000000000.0)
	};

	public static CalcResult Evaluate(string? expression, Func<string, string, double?>? rate = null)
	{
		if (string.IsNullOrWhiteSpace(expression))
		{
			return CalcResult.Error("");
		}
		string trimmed = expression.Trim();
		if (TrySplitConversion(trimmed, out string amountExpression, out string sourceUnit, out string targetUnit))
		{
			return EvaluateConversion(amountExpression, sourceUnit, targetUnit, rate);
		}
		try
		{
			var parser = new ExpressionParser(trimmed);
			double result = parser.ParseExpression();
			parser.RequireEndOfInput();
			return double.IsFinite(result) ? new CalcResult(true, result, FormatNumber(result)) : CalcResult.Error("Not a number");
		}
		catch (FormatException exception)
		{
			return CalcResult.Error(exception.Message);
		}
	}

	public static string FormatNumber(double value)
	{
		if (value == Math.Floor(value) && Math.Abs(value) < 1000000000000000.0)
		{
			return value.ToString("#,0", CultureInfo.InvariantCulture);
		}
		double rounded = double.Parse(value.ToString("G10", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
		if (!(Math.Abs(rounded) >= 1000000000000000.0) && (!(Math.Abs(rounded) < 1E-06) || rounded == 0.0))
		{
			return rounded.ToString("#,0.##########", CultureInfo.InvariantCulture);
		}
		return rounded.ToString("G6", CultureInfo.InvariantCulture);
	}

	private static bool TrySplitConversion(string expression, out string amountExpression, out string sourceUnit, out string targetUnit)
	{
		amountExpression = sourceUnit = targetUnit = "";
		string[] tokens = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		int separatorIndex = Array.FindLastIndex(tokens, (string token) => token.Equals("in", StringComparison.OrdinalIgnoreCase) || token.Equals("to", StringComparison.OrdinalIgnoreCase));
		if (separatorIndex < 1 || separatorIndex != tokens.Length - 2)
		{
			return false;
		}
		targetUnit = tokens[^1];
		string amountAndUnit = string.Join(' ', tokens[..separatorIndex]);
		int unitStart = amountAndUnit.Length;
		while (unitStart > 0 && char.IsLetter(amountAndUnit[unitStart - 1]))
		{
			unitStart--;
		}
		sourceUnit = amountAndUnit.Substring(unitStart);
		amountExpression = amountAndUnit.Substring(0, unitStart).Trim();
		if (sourceUnit.Length > 0 && amountExpression.Length > 0 && IsConversionUnitCandidate(sourceUnit))
		{
			return IsConversionUnitCandidate(targetUnit);
		}
		return false;
	}

	private static bool IsConversionUnitCandidate(string unit)
	{
		return s_unitFactors.ContainsKey(unit) || IsTemperatureUnit(unit) || (unit.Length == 3 && unit.All(char.IsLetter));
	}

	private static CalcResult EvaluateConversion(string amountExpression, string sourceUnit, string targetUnit, Func<string, string, double?>? rate)
	{
		CalcResult result = Evaluate(amountExpression, rate);
		if (!result.Ok)
		{
			return result;
		}
		double amount = result.Value;
		if (IsTemperatureUnit(sourceUnit) && IsTemperatureUnit(targetUnit))
		{
			double celsius = ((char.ToLowerInvariant(sourceUnit[0]) == 'f') ? ((amount - 32.0) * 5.0 / 9.0) : amount);
			double convertedTemperature = ((char.ToLowerInvariant(targetUnit[0]) == 'f') ? (celsius * 9.0 / 5.0 + 32.0) : celsius);
			return new CalcResult(true, convertedTemperature, $"{FormatNumber(convertedTemperature)} °{char.ToUpperInvariant(targetUnit[0])}");
		}
		if (s_unitFactors.TryGetValue(sourceUnit, out var source) && s_unitFactors.TryGetValue(targetUnit, out var target))
		{
			if (source.Kind != target.Kind)
			{
				return CalcResult.Error("Can't turn " + sourceUnit + " into " + targetUnit);
			}
			double convertedAmount = amount * source.Factor / target.Factor;
			return new CalcResult(true, convertedAmount, FormatNumber(convertedAmount) + " " + targetUnit);
		}
		if (sourceUnit.Length == 3 && targetUnit.Length == 3)
		{
			if (rate?.Invoke(sourceUnit.ToUpperInvariant(), targetUnit.ToUpperInvariant()) is double exchangeRate)
			{
				double convertedCurrency = amount * exchangeRate;
				return new CalcResult(true, convertedCurrency, convertedCurrency.ToString("#,0.00", CultureInfo.InvariantCulture) + " " + targetUnit.ToUpperInvariant());
			}
			return CalcResult.Error("No rate for that pair yet");
		}
		return CalcResult.Error("Can't turn " + sourceUnit + " into " + targetUnit);
	}

	private static bool IsTemperatureUnit(string unit)
	{
		if (unit == "c" || unit == "C" || unit == "f" || unit == "F")
		{
			return true;
		}
		return false;
	}
}
