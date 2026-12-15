using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static Grid BuildHotkeyEditorRow(string title, string hotkey, Action<string> onChanged, Func<ModifierKeys>? readModifiers = null)
	{
		var hotkeyEditor = new HotkeyBindingEditor
		{
			PendingBinding = hotkey,
			OnBindingChanged = onChanged,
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
		return BuildSettingRow(title, "", BuildInlineEditorWithSave(hotkeyEditor.BindingBox, hotkeyEditor.SaveButton), true);
	}

	private static IReadOnlyList<HotkeyBinding> UpsertHotkeyBinding(IReadOnlyList<HotkeyBinding> bindings, string action, string hotkey)
	{
		var updated = bindings.Where(binding => binding.Action != action).ToList();
		updated.Add(new HotkeyBinding(action, hotkey));
		return updated.AsReadOnly();
	}

	private static string FormatPressedModifiers(ModifierKeys modifiers)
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
