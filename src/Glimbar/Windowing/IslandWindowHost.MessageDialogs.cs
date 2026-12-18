using System;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static bool ShowBlockingMessageDialog(string title, string message, string primaryText, string secondaryText, bool activate = false) =>
		_messageDialogService.ShowBlockingMessageDialog(title, message, primaryText, secondaryText, activate);

	internal static void ConfirmStoreAppUninstall(AppSettings settings, string target, Action fallback) =>
		_messageDialogService.ConfirmStoreAppUninstall(settings, target, fallback);

	public static void ShowInformationDialog(AppSettings settings, string title, string message) =>
		_messageDialogService.ShowInformationDialog(settings, title, message);

	public static void ShowBorderlessCapturePrompt(AppSettings settings, Action onContinueWithoutCapture, Action onCaptureReady) =>
		_messageDialogService.ShowBorderlessCapturePrompt(settings, onContinueWithoutCapture, onCaptureReady);
}
