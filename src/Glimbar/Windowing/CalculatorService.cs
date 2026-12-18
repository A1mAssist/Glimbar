using System;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed class CalculatorService
{
	private readonly ICalculatorServices _services;
	private CalculatorWindow? _window;
	private bool _open;

	public CalculatorService(ICalculatorServices services)
	{
		_services = services;
	}

	public bool IsOpen => Volatile.Read(ref _open);

	public void Show(AppSettings settings, string expression,
		Func<string, string, double?> convertCurrency, Action<string, string> onSave)
	{
		_services.GetUiDispatcher().BeginInvoke(() =>
		{
			_services.ApplyThemeSettings(settings);
			CalculatorWindow? window = _window;
			if (window is null || !window.Dialog.IsVisible)
			{
				window = CreateWindow(expression, convertCurrency, onSave);
				_window = window;
				Volatile.Write(ref _open, true);
			}
			_services.ActivateWindow(window.Dialog);
		});
	}

	private CalculatorWindow CreateWindow(string expression,
		Func<string, string, double?> convertCurrency, Action<string, string> onSave)
	{
		var calculator = new CalculatorWindow(_services, expression, convertCurrency, onSave);
		calculator.ExpressionBox.TextChanged += calculator.OnExpressionChanged;
		calculator.ExpressionBox.KeyDown += calculator.OnExpressionKeyDown;
		calculator.Dialog.KeyDown += calculator.OnWindowKeyDown;
		calculator.Dialog.Closed += (_, _) => OnWindowClosed(calculator);
		calculator.Title.MouseLeftButtonDown += calculator.OnTitleMouseDown;
		_services.ConfigureDialogWindow(calculator.Dialog, calculator.Content, 20.0, false, true);
		calculator.Dialog.SourceInitialized += calculator.OnSourceInitialized;
		calculator.Dialog.Loaded += calculator.OnCalculatorLoaded;
		return calculator;
	}

	private void OnWindowClosed(CalculatorWindow window)
	{
		if (!ReferenceEquals(_window, window))
		{
			return;
		}
		_window = null;
		Volatile.Write(ref _open, false);
	}
}
