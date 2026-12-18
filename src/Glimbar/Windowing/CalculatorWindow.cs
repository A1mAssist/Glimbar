using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.Formatting;

namespace Glimbar.Windowing;

internal sealed class CalculatorWindow
{
	private readonly ICalculatorServices _services;
	private readonly Func<string, string, double?> _convertCurrency;
	private readonly Action<string, string> _saveCalculation;
	private readonly TextBlock _resultLabel;
	private readonly TextBlock _hintLabel;
	private readonly StackPanel _historyPanel;

	public CalculatorWindow(ICalculatorServices services, string expression,
		Func<string, string, double?> convertCurrency, Action<string, string> onSave)
	{
		_services = services;
		_convertCurrency = convertCurrency;
		_saveCalculation = onSave;
		ExpressionBox = services.CreateTextBox(expression, 0.0);
		_resultLabel = new TextBlock
		{
			Foreground = services.PrimaryTextBrush,
			FontFamily = services.BodyFontFamily,
			FontSize = 26.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(2.0, 12.0, 0.0, 0.0),
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		_hintLabel = new TextBlock
		{
			Foreground = services.SecondaryTextBrush,
			FontFamily = services.BodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(2.0, 2.0, 0.0, 0.0),
			Text = GlimbarLocalization.Translate("Try 18% of 2400, 5 km in mi, 100 usd to inr, 72 f in c.")
		};
		_historyPanel = new StackPanel
		{
			Margin = new Thickness(0.0, 12.0, 0.0, 0.0)
		};
		Dialog = new Window
		{
			Title = GlimbarLocalization.Translate("Calculator"),
			Width = 420.0,
			SizeToContent = SizeToContent.Height,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterScreen,
			Topmost = true,
			Icon = services.GetApplicationIcon()
		};
		ExpressionBox.Width = double.NaN;
		ExpressionBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		ExpressionBox.FontSize = 17.0;
		ExpressionBox.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		Title = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Calculator"),
			Foreground = services.PrimaryTextBrush,
			FontFamily = services.BodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		Content = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				Title,
				ExpressionBox,
				_resultLabel,
				_hintLabel,
				_historyPanel
			}
		};
	}

	public Window Dialog { get; }

	public TextBox ExpressionBox { get; }

	public FrameworkElement Title { get; }

	public FrameworkElement Content { get; }

	internal CalcResult EvaluateExpression()
	{
		return UnitExpressionCalculator.Evaluate(NormalizeCalculatorPercent(ExpressionBox.Text), _convertCurrency);
	}

	internal void RefreshResult()
	{
		CalcResult result = EvaluateExpression();
		_resultLabel.Text = (result.Ok ? ("= " + result.Text) : "");
		TextBlock textBlock = _hintLabel;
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
		_saveCalculation(text, result.Text);
		string value = result.Text.Split(' ')[0].Replace(",", "");
		CopyResult(value);
		TextBlock textBlock = new TextBlock
		{
			Text = text + " = " + result.Text,
			Foreground = _services.SecondaryTextBrush,
			FontFamily = _services.BodyFontFamily,
			FontSize = 13.0,
			Margin = new Thickness(2.0, 3.0, 0.0, 3.0),
			Cursor = Cursors.Hand,
			TextTrimming = TextTrimming.CharacterEllipsis,
			ToolTip = GlimbarLocalization.Translate("Copy")
		};
		textBlock.MouseLeftButtonUp += (_, _) => CopyResult(value);
		_historyPanel.Children.Insert(0, textBlock);
		while (_historyPanel.Children.Count > 5)
		{
			_historyPanel.Children.RemoveAt(_historyPanel.Children.Count - 1);
		}
		_hintLabel.Text = GlimbarLocalization.Translate("Kept and copied.");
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

	private static string NormalizeCalculatorPercent(string expression)
	{
		return Regex.Replace(expression, "%\\s*of\\b", "% *", RegexOptions.IgnoreCase);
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
			Dialog.Close();
		}
	}

	internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
	{
		_services.TryDragWindow(Dialog);
	}

	internal void OnSourceInitialized(object? _, EventArgs e)
	{
		_services.ApplyProcessWindowIcons(Dialog);
	}

	internal void OnCalculatorLoaded(object sender, RoutedEventArgs e)
	{
		ExpressionBox.Focus();
		ExpressionBox.SelectAll();
		RefreshResult();
	}
}
