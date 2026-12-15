namespace Glimbar.Core.Taskbar.Model;

public static class LocaleIdentity
{
	private const uint _userDefaultLocaleId = 1024u;

	public static bool ShouldForwardTaskbandMessage(uint message, uint shellHookMessage)
	{
		return message == shellHookMessage || message is
			1074u or 1084u or 1088u or 1089u or 1091u or 1092u or 1095u or 1096u or 1103u or 1111u;
	}
}
