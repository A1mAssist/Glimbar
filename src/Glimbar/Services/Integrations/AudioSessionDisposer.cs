using System;
using Glimbar.App;
using NAudio.CoreAudioApi;

namespace Glimbar.Services.Integrations;

internal static class AudioSessionDisposer
{
	public static void DisposeSession(AudioSessionControl session, string logContext)
	{
		try
		{
			session.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log(logContext + ": " + exception.Message);
		}
		finally
		{
			GC.SuppressFinalize(session);
		}
	}
}
