using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class ColorHexEditor
	{
		private readonly Action<string> _onChanged;
		private string _appliedColor;

		public List<(Ellipse Ring, string Hex)> ColorSwatches { get; } = [];
		public TextBox HexInput { get; }
		public Button SaveButton { get; } = CreateSaveButton();

		public ColorHexEditor(string initialColor, Action<string> onChanged)
		{
			_appliedColor = initialColor;
			_onChanged = onChanged;
			HexInput = CreateTextBox(initialColor, 78);
			HexInput.Margin = new Thickness(6, 0, 0, 0);
			HexInput.MaxLength = 7;
			HexInput.TextChanged += (_, _) => SetSaveButtonEnabled(SaveButton,
				!string.Equals(NormalizeHexColor(HexInput.Text), _appliedColor, StringComparison.OrdinalIgnoreCase));
			HexInput.KeyDown += (_, e) =>
			{
				if (e.Key == Key.Return) SaveAndClearFocus();
			};
			HexInput.LostKeyboardFocus += (_, _) => CommitHexInput();
			SaveButton.Click += (_, _) => SaveAndClearFocus();
		}

		private void SaveAndClearFocus()
		{
			CommitHexInput();
			Keyboard.ClearFocus();
		}

		public void CommitHexInput()
		{
			string color = NormalizeHexColor(HexInput.Text);
			if (color.Length == 7 && !color.AsSpan(1).ContainsAnyExcept("0123456789ABCDEF"))
			{
				ApplyColor(color, fromTextBox: true);
				return;
			}

			HexInput.Text = _appliedColor;
			SetSaveButtonEnabled(SaveButton, false);
		}

		public void ApplyColor(string hexColor, bool fromTextBox)
		{
			hexColor = hexColor.ToUpperInvariant();
			foreach (var (ring, hex) in ColorSwatches)
			{
				ring.Stroke = string.Equals(hex, hexColor, StringComparison.OrdinalIgnoreCase) ? _accentBrush : Brushes.Transparent;
			}

			bool changed = !string.Equals(hexColor, _appliedColor, StringComparison.OrdinalIgnoreCase);
			_appliedColor = hexColor;
			if (!fromTextBox) HexInput.Text = hexColor;
			if (!changed)
			{
				SetSaveButtonEnabled(SaveButton, false);
				return;
			}
			_onChanged(hexColor);
			if (fromTextBox) ShowSaveButtonConfirmation(SaveButton);
		}
	}
}
