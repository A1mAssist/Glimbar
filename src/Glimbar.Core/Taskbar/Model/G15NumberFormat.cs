using System;
using System.Globalization;

namespace Glimbar.Core.Taskbar.Model;

public static class G15NumberFormat
{
	private sealed class G15NumberFormatState(string expression)
	{
		private readonly string _expression = expression;

		private int _position;

		public int OperatorCount { get; private set; }

		public bool IsAtEnd()
		{
			SkipWhitespace();
			return _position >= _expression.Length;
		}

		public double? ParseExpression()
		{
			double? total = ParseTerm();
			while (total.HasValue)
			{
				SkipWhitespace();
				if (!Consume('+') && !Consume('-'))
				{
					break;
				}
				bool subtract = _expression[_position - 1] == '-';
				OperatorCount++;
				double? term = ParseTerm();
				if (!term.HasValue)
				{
					return null;
				}
				total = (subtract ? (total - term) : (total + term));
			}
			return total;
		}

		private double? ParseTerm()
		{
			double? product = ParsePower();
			while (product.HasValue)
			{
				SkipWhitespace();
				if (Consume('*') || Consume('×') || Consume('x') || Consume('X'))
				{
					OperatorCount++;
					double? factor = ParsePower();
					product *= factor;
				}
				else if (Consume('/') || Consume('÷'))
				{
					OperatorCount++;
					double? factor = ParsePower();
					if (!factor.HasValue || factor.GetValueOrDefault() == 0.0)
					{
						return null;
					}
					product /= factor;
				}
				else
				{
					if (Peek() != '(')
					{
						break;
					}
					OperatorCount++;
					double? factor = ParsePower();
					product *= factor;
				}
			}
			return product;
		}

		private double? ParsePower()
		{
			double? result = ParseUnary();
			SkipWhitespace();
			if (!result.HasValue || !Consume('^'))
			{
				return result;
			}
			OperatorCount++;
			double? exponent = ParsePower();
			if (exponent.HasValue)
			{
				return Math.Pow(result.Value, exponent.Value);
			}
			return null;
		}

		private double? ParseUnary()
		{
			SkipWhitespace();
			if (Consume('-'))
			{
				return 0.0 - ParseUnary();
			}
			if (Consume('+'))
			{
				return ParseUnary();
			}
			return ParsePrimary();
		}

		private double? ParsePrimary()
		{
			SkipWhitespace();
			if (Consume('('))
			{
				double? result = ParseExpression();
				SkipWhitespace();
				if (!result.HasValue || !Consume(')'))
				{
					return null;
				}
				return result;
			}
			int start = _position;
			while (_position < _expression.Length && (char.IsAsciiDigit(_expression[_position]) || _expression[_position] == '.'))
			{
				_position++;
			}
			if (_position == start)
			{
				return null;
			}
			if (!double.TryParse(_expression.AsSpan(start, _position - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
			{
				return null;
			}
			return number;
		}

		private char Peek()
		{
			SkipWhitespace();
			if (_position >= _expression.Length)
			{
				return '\0';
			}
			return _expression[_position];
		}

		private bool Consume(char expected)
		{
			if (_position >= _expression.Length || _expression[_position] != expected)
			{
				return false;
			}
			_position++;
			return true;
		}

		private void SkipWhitespace()
		{
			while (_position < _expression.Length && char.IsWhiteSpace(_expression[_position]))
			{
				_position++;
			}
		}
	}

	private const int _maxExpressionLength = 200;

	public static double? EvaluateExpression(string expression)
	{
		string trimmed = expression.Trim();
		if (trimmed.StartsWith('='))
		{
			trimmed = trimmed.Substring(1);
		}
		if (trimmed.Length == 0 || trimmed.Length > _maxExpressionLength)
		{
			return null;
		}
		G15NumberFormatState parser = new G15NumberFormatState(trimmed);
		double? result = parser.ParseExpression();
		if (result.HasValue)
		{
			double value = result.GetValueOrDefault();
			if (parser.IsAtEnd() && parser.OperatorCount != 0 && !double.IsNaN(value) && !double.IsInfinity(value))
			{
				return value;
			}
		}
		return null;
	}

	public static string FormatResult(double number)
	{
		double rounded = Math.Round(number, 10);
		if (Math.Abs(rounded) >= 1000000000000000.0)
		{
			return rounded.ToString("G15", CultureInfo.InvariantCulture);
		}
		return rounded.ToString("0.##########", CultureInfo.InvariantCulture);
	}
}
