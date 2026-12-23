using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private readonly Dictionary<string, TextBlock> _hotkeyStatusLabels = new(StringComparer.Ordinal);

	internal Grid BuildHotkeyEditorRow(string action, string title, string hotkey, HotkeyRegistrationState registrationState,
		Action<string> onChanged, Func<ModifierKeys>? readModifiers = null)
	{
		TextBlock status = CreateTextBlock("", _accentTextBrush, 11.5, FontWeights.SemiBold);
		status.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		status.TextWrapping = TextWrapping.Wrap;
		ApplyHotkeyStatus(status, action, registrationState);
		_hotkeyStatusLabels[action] = status;
		var hotkeyEditor = new HotkeyBindingEditor
		{
			Owner = this,
			Command = action,
			PendingBinding = hotkey,
			OnBindingChanged = gesture =>
			{
				ApplyHotkeyStatus(status, action, HotkeyRegistrationState.Unset);
				onChanged(gesture);
			},
			ReadModifiers = readModifiers ?? (() => Keyboard.Modifiers),
			CapturePrompt = GlimbarLocalization.Translate("Press keys…"),
			BindingBox = CreateTextBox(hotkey, 170.0),
			SaveButton = CreateSaveButton("Save"),
			SavedBinding = hotkey
		};
		hotkeyEditor.BindingBox.FontFamily = _monoFontFamily;
		hotkeyEditor.BindingBox.IsReadOnly = true;
		hotkeyEditor.BindingBox.TextAlignment = TextAlignment.Center;
		hotkeyEditor.BindingBox.Cursor = Cursors.Hand;
		AutomationProperties.SetHelpText(hotkeyEditor.BindingBox, GlimbarLocalization.Translate("Press Enter or Space to record a shortcut. Esc cancels."));
		hotkeyEditor.RefreshBindingText();
		hotkeyEditor.BindingBox.PreviewMouseLeftButtonDown += (_, _) => hotkeyEditor.BeginCapture();
		hotkeyEditor.BindingBox.LostFocus += (_, _) => hotkeyEditor.FinishCapture();
		hotkeyEditor.BindingBox.PreviewKeyUp += hotkeyEditor.OnBindingPreviewKeyUp;
		hotkeyEditor.BindingBox.PreviewKeyDown += hotkeyEditor.OnBindingPreviewKeyDown;
		hotkeyEditor.SaveButton.Click += (_, _) => hotkeyEditor.FinishCapture();
		RegisterDeferredAction(hotkeyEditor.SaveBinding);
		return BuildSettingRow(title, "", BuildInlineEditorWithSave(hotkeyEditor.BindingBox, hotkeyEditor.SaveButton), true, status);
	}

	private void ApplyHotkeyStatus(TextBlock status, string action, HotkeyRegistrationState state)
	{
		string message = state switch
		{
			_ when action == IslandActionCatalog.Launchpad && !Latest.LaunchpadEnabled =>
				GlimbarLocalization.Translate("Turn on Launchpad to use this shortcut."),
			HotkeyRegistrationState.Duplicate => GlimbarLocalization.Translate("Not registered: another Glimbar action uses this shortcut."),
			HotkeyRegistrationState.Unavailable => GlimbarLocalization.Translate("Not registered: another app is using this shortcut."),
			HotkeyRegistrationState.Invalid => GlimbarLocalization.Translate("Not registered: this shortcut is not supported."),
			_ => ""
		};
		status.Text = message;
		status.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	public void RefreshHotkeyRegistrationResults(IEnumerable<HotkeyRegistrationResult> results)
	{
		HotkeyRegistrationResult[] snapshot = results.ToArray();
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
		if (dispatcher == null)
			return;
		dispatcher.BeginInvoke((Action)(() =>
		{
			foreach (HotkeyRegistrationResult result in snapshot)
			{
				if (_hotkeyStatusLabels.TryGetValue(result.Action, out TextBlock? status))
					ApplyHotkeyStatus(status, result.Action, result.State);
			}
		}));
	}

	private IReadOnlyList<HotkeyBinding> UpsertHotkeyBinding(IReadOnlyList<HotkeyBinding> bindings, string action, string hotkey)
	{
		var updated = bindings.Where(binding => binding.Action != action).ToList();
		updated.Add(new HotkeyBinding(action, hotkey));
		return updated.AsReadOnly();
	}

	private string FormatPressedModifiers(ModifierKeys modifiers)
	{
		List<string> list = new List<string>(4);
		if (modifiers.HasFlag(ModifierKeys.Control))
		{
			list.Add("Ctrl");
		}
		if (modifiers.HasFlag(ModifierKeys.Alt))
		{
			list.Add("Alt");
		}
		if (modifiers.HasFlag(ModifierKeys.Shift))
		{
			list.Add("Shift");
		}
		if (modifiers.HasFlag(ModifierKeys.Windows))
		{
			list.Add("Win");
		}
		return string.Join("+", list);
	}
}
