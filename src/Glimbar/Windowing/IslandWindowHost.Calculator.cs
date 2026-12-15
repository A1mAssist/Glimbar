using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static bool IsCalculatorOpen => Volatile.Read(in _calculatorOpen);

	internal static void ShowCalculatorEditor(AppSettings settings, string expression,
		Func<string, string, double?> convertCurrency, Action<string, string> onSave)
	{
		GetUiDispatcher().BeginInvoke(() =>
		{
			ApplyThemeSettings(settings);
			if (_calculatorWindow is not { IsVisible: true })
			{
				_calculatorWindow = CreateCalculatorWindow(expression, convertCurrency, onSave);
				Volatile.Write(ref _calculatorOpen, true);
			}
			ActivateWindow(_calculatorWindow);
		});
	}

	private static Window CreateCalculatorWindow(string expression, Func<string, string, double?> convertCurrency, Action<string, string> onSave)
	{
		var calculator = new CalculatorWindowState
		{
			ConvertCurrency = convertCurrency,
			SaveCalculation = onSave,
			ExpressionBox = CreateTextBox(expression, 0.0),
			ResultLabel = new TextBlock
			{
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 26.0,
				FontWeight = FontWeights.SemiBold,
				Margin = new Thickness(2.0, 12.0, 0.0, 0.0),
				TextTrimming = TextTrimming.CharacterEllipsis
			},
			HintLabel = new TextBlock
			{
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 11.5,
				Margin = new Thickness(2.0, 2.0, 0.0, 0.0),
				Text = GlimbarLocalization.Translate("Try 18% of 2400, 5 km in mi, 100 usd to inr, 72 f in c.")
			},
			HistoryPanel = new StackPanel
			{
				Margin = new Thickness(0.0, 12.0, 0.0, 0.0)
			},
			CalculatorWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Calculator"),
				Width = 420.0,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = GetApplicationIcon()
			}
		};
		calculator.ExpressionBox.Width = double.NaN;
		calculator.ExpressionBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		calculator.ExpressionBox.FontSize = 17.0;
		calculator.ExpressionBox.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		calculator.ExpressionBox.TextChanged += calculator.OnExpressionChanged;
		calculator.ExpressionBox.KeyDown += calculator.OnExpressionKeyDown;
		calculator.CalculatorWindow.KeyDown += calculator.OnWindowKeyDown;
		calculator.CalculatorWindow.Closed += delegate
		{
			_calculatorWindow = null;
			Volatile.Write(ref _calculatorOpen, value: false);
		};
		TextBlock textBlock = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Calculator"),
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		textBlock.MouseLeftButtonDown += calculator.OnTitleMouseDown;
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				textBlock,
				calculator.ExpressionBox,
				calculator.ResultLabel,
				calculator.HintLabel,
				calculator.HistoryPanel
			}
		};
		ConfigureDialogWindow(calculator.CalculatorWindow, stackPanel, 20.0, false, true);
		calculator.CalculatorWindow.SourceInitialized += calculator.OnSourceInitialized;
		calculator.CalculatorWindow.Loaded += calculator.OnCalculatorLoaded;
		return calculator.CalculatorWindow;
	}

	internal static string NormalizeCalculatorPercent(string expression)
	{
		return Regex.Replace(expression, "%\\s*of\\b", "% *", RegexOptions.IgnoreCase);
	}
}
