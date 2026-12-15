using System;
using Glimbar.Core.Security;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class CrashHandler
{
	private const uint MessageBoxErrorIcon = 16u;

	private const uint MessageBoxSetForeground = 65536u;

	private const uint MessageBoxTopmost = 262144u;

	public static void ShowCrashDialog(Exception exception)
	{
		NativeMessage nativeMessage;
		while (Win32NativeApi.PeekMessage(out nativeMessage, 0, 18u, 18u, 1u))
		{
		}
		(string title, StartupWords words) = GetCrashDialogText();
		string message = StartupWordsFormatter.Format(exception is GraphicsCaptureException, exception.Message, GlimbarAppDataPaths.GetEffectiveLogPath(), words);
		Win32NativeApi.MessageBox(0, message, title, 327696u);
	}

	private static (string Title, StartupWords Words) GetCrashDialogText()
	{
		const string graphicsAdvice = "Try updating your graphics driver. If the problem continues, check the log for details.";
		try
		{
			return (Title: GlimbarLocalization.Translate("Glimbar hit a problem"), Words: new StartupWords(GlimbarLocalization.Translate("Glimbar could not start its graphics on this PC."), GlimbarLocalization.Translate(graphicsAdvice), GlimbarLocalization.Translate("Details:"), GlimbarLocalization.Translate("Log:"), GlimbarLocalization.Translate("Glimbar hit a problem and had to close.")));
		}
		catch (Exception)
		{
			return (Title: "Glimbar hit a problem", Words: new StartupWords("Glimbar could not start its graphics on this PC.", graphicsAdvice, "Details:", "Log:", "Glimbar hit a problem and had to close."));
		}
	}
}
