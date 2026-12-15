using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.Formatting;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class CalculatorWindowState
	{
		public required TextBox ExpressionBox;

		public required Func<string, string, double?> ConvertCurrency;

		public required TextBlock ResultLabel;

		public required TextBlock HintLabel;

		public required Action<string, string> SaveCalculation;

		public required StackPanel HistoryPanel;

		public required Window CalculatorWindow;

		internal CalcResult EvaluateExpression()
		{
			return global::Glimbar.Core.Formatting.UnitExpressionCalculator.Evaluate(NormalizeCalculatorPercent(ExpressionBox.Text), ConvertCurrency);
		}

		internal void RefreshResult()
		{
			CalcResult result = EvaluateExpression();
			ResultLabel.Text = (result.Ok ? ("= " + result.Text) : "");
			TextBlock textBlock = HintLabel;
			string text;
			if (ExpressionBox.Text.Trim().Length != 0)
			{
				text = (result.Ok ? GlimbarLocalization.Translate("Enter keeps it and copies it.") : GlimbarLocalization.Translate(result.Text));
			}
			else
			{
				text = GlimbarLocalization.Translate("Try 18% of 2400, 5 km in mi, 100 usd to inr, 72 f in c.");
			}
			textBlock.Text = text;
		}

		internal void KeepAndCopyResult()
		{
			CalcResult result = EvaluateExpression();
			if (!result.Ok)
			{
				return;
			}
			string text = ExpressionBox.Text.Trim();
			SaveCalculation(text, result.Text);
			string value = result.Text.Split(' ')[0].Replace(",", "");
			CopyResult(value);
			TextBlock textBlock = new TextBlock
			{
				Text = text + " = " + result.Text,
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 13.0,
				Margin = new Thickness(2.0, 3.0, 0.0, 3.0),
				Cursor = Cursors.Hand,
				TextTrimming = TextTrimming.CharacterEllipsis,
				ToolTip = GlimbarLocalization.Translate("Copy")
			};
			textBlock.MouseLeftButtonUp += (_, _) => CopyResult(value);
			HistoryPanel.Children.Insert(0, textBlock);
			while (HistoryPanel.Children.Count > 5)
			{
				HistoryPanel.Children.RemoveAt(HistoryPanel.Children.Count - 1);
			}
			HintLabel.Text = GlimbarLocalization.Translate("Kept and copied.");
			ExpressionBox.SelectAll();
		}

		private static void CopyResult(string value)
		{
			try
			{
				Clipboard.SetText(value);
			}
			catch (ExternalException error)
			{
				// Leave the result in history so the user can retry when the clipboard is free.
				AppLogger.Log($"Calculator clipboard unavailable ({error.ErrorCode:X8})");
			}
		}

		internal void OnExpressionChanged(object sender, TextChangedEventArgs e)
		{
			RefreshResult();
		}

		internal void OnExpressionKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				KeepAndCopyResult();
			}
		}

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				CalculatorWindow.Close();
			}
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			TryDragWindow(CalculatorWindow);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(CalculatorWindow);
		}

		internal void OnCalculatorLoaded(object sender, RoutedEventArgs e)
		{
			ExpressionBox.Focus();
			ExpressionBox.SelectAll();
			RefreshResult();
		}
	}
}
