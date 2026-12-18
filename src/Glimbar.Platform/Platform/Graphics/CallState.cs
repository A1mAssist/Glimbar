using System;

namespace Glimbar.Platform.Graphics;

public record struct CallState(bool InCall, TimeSpan Elapsed, bool Muted, string Meeting = "", string App = "", float MicLevel = 0f, float SpeakerLevel = 0f, bool MicTest = false, bool CameraOn = false, bool Sharing = false)
{
	public static readonly CallState Empty = new CallState(false, TimeSpan.Zero, false, "", "");
}
