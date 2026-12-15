namespace Glimbar.Core.Agents.Activity;

public record struct PrivacySnapshot(bool Microphone, bool Camera, bool Screen)
{
	public static readonly PrivacySnapshot None = new PrivacySnapshot(false, false, false);

	public string Label
	{
		get
		{
			PrivacySnapshot privacySnapshot = this;
			if (!privacySnapshot.Screen)
			{
				if (privacySnapshot.Camera)
				{
					if (privacySnapshot.Microphone)
					{
						return "Camera and mic";
					}
					return "Camera on";
				}
				if (privacySnapshot.Microphone)
				{
					return "Mic on";
				}
				return "";
			}
			return "Sharing screen";
		}
	}

	public bool Any
	{
		get
		{
			if (!Microphone && !Camera)
			{
				return Screen;
			}
			return true;
		}
	}
}
