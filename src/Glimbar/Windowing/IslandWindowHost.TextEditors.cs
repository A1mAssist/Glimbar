using System;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowTextInputDialog(AppSettings settings, string title, string description, Action<string> onSubmit) =>
		_textEditorService.ShowTextInputDialog(settings, title, description, onSubmit);

	public static void ShowMultilineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave) =>
		_textEditorService.ShowMultilineTextEditor(settings, getInitialText, onSave);

	public static void ShowSingleLineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave) =>
		_textEditorService.ShowSingleLineTextEditor(settings, getInitialText, onSave);
}
