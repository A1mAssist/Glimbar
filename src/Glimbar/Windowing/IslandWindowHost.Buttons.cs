using System;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Button CreateTextButton(string text, Action onClick) => _windowControlFactory.CreateTextButton(text, onClick);

	private static Button CreateTextButton(string text) => _windowControlFactory.CreateTextButton(text);

	private static Border CreateCloseButton(string toolTip, Action onClick, bool visible = false) =>
		_windowControlFactory.CreateCloseButton(toolTip, onClick, visible);

	private static Button CreateTagButton(string text, Action onClick) => _windowControlFactory.CreateTagButton(text, onClick);

	private static void ShowTemporaryButtonText(Button button, string originalText, string temporaryText)
	{
		button.Content = temporaryText;
		if (button.Tag is not DispatcherTimer resetTimer)
		{
			resetTimer = new DispatcherTimer { Interval = _buttonTextResetInterval };
			resetTimer.Tick += (_, _) =>
			{
				StopFeedbackTimer(resetTimer);
				button.Content = GlimbarLocalization.Translate(originalText);
			};
			button.Tag = resetTimer;
		}
		resetTimer.Stop();
		StartFeedbackTimer(resetTimer);
	}
}
