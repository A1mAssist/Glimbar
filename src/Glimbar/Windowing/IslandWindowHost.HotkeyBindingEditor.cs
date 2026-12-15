using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Security;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class HotkeyBindingEditor
	{
		public required TextBox BindingBox;

		public required string PendingBinding;

		private bool _hasCapturedBinding;

		public required Button SaveButton;

		public required string SavedBinding;

		public required Action<string> OnBindingChanged;

		private bool _isCapturing;

		public required Func<ModifierKeys> ReadModifiers;

		public required string CapturePrompt;

		internal void RefreshBindingText()
		{
			BindingBox.Text = PendingBinding.Length > 0 ? PendingBinding : GlimbarLocalization.Translate("Not set");
			BindingBox.Foreground = PendingBinding.Length > 0 ? _primaryTextBrush : _mutedTextBrush;
		}

		private void SetPendingBinding(string binding)
		{
			PendingBinding = binding;
			_hasCapturedBinding = true;
			RefreshBindingText();
			BindingBox.Foreground = _primaryTextBrush;
			SetSaveButtonEnabled(SaveButton, PendingBinding != SavedBinding);
		}

		internal void SaveBinding()
		{
			if (PendingBinding == SavedBinding) return;
			SavedBinding = PendingBinding;
			OnBindingChanged(SavedBinding);
			ShowSaveButtonConfirmation(SaveButton);
		}

		internal void BeginCapture()
		{
			_isCapturing = true;
			_hasCapturedBinding = false;
			BindingBox.Text = CapturePrompt;
			BindingBox.Foreground = _primaryTextBrush;
		}

		internal void FinishCapture()
		{
			if (!_isCapturing) return;
			_isCapturing = false;
			SaveBinding();
			RefreshBindingText();
		}

		internal void OnBindingPreviewKeyUp(object sender, KeyEventArgs e)
		{
			if (_isCapturing && !_hasCapturedBinding)
			{
				ShowModifiers(FormatPressedModifiers(ReadModifiers()));
			}
		}

		private void ShowModifiers(string modifiers)
		{
			BindingBox.Text = modifiers.Length > 0 ? modifiers + "+" : CapturePrompt;
		}

		internal void OnBindingPreviewKeyDown(object sender, KeyEventArgs e)
		{
			Key key = e.Key == Key.System ? e.SystemKey : e.Key;
			var pressed = ReadModifiers();
			if (key == Key.Tab && pressed is ModifierKeys.None or ModifierKeys.Shift)
				return; // WPF moves focus in either direction. LostFocus commits any completed edit.
			if (!_isCapturing)
			{
				if (pressed == ModifierKeys.None && key is Key.Return or Key.Space)
				{
					e.Handled = true;
					if (!e.IsRepeat) BeginCapture();
				}
				return;
			}
			e.Handled = true;
			if (e.IsRepeat) return;
			if (key is Key.Back or Key.Delete)
			{
				SetPendingBinding("");
				return;
			}
			if (key == Key.Escape)
			{
				PendingBinding = SavedBinding;
				SetSaveButtonEnabled(SaveButton, false);
				FinishCapture();
				return;
			}
			string modifiers = FormatPressedModifiers(pressed);
			if (key == Key.Return && modifiers.Length == 0)
			{
				FinishCapture();
				return;
			}
			_hasCapturedBinding = false;
			if (key is Key.LWin or Key.RWin or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt)
			{
				ShowModifiers(modifiers);
				return;
			}
			if (modifiers.Length == 0)
			{
				BindingBox.Text = GlimbarLocalization.Translate("Hold Ctrl, Alt, Shift or Win too");
				return;
			}
			string shortcutText = modifiers + "+" + HotkeyGesture.FormatKey((uint)KeyInterop.VirtualKeyFromKey(key));
			if (!HotkeyGesture.TryParse(shortcutText, out _))
			{
				BindingBox.Text = GlimbarLocalization.Translate("That key cannot be bound");
			}
			else
			{
				SetPendingBinding(shortcutText);
			}
		}
	}
}
