using System;

namespace Glimbar.Platform.Graphics;

internal readonly struct CapturedFrame(ScreenCaptureService? source, GlassBackdrop? backdrop) : IDisposable
{
	public GlassBackdrop? Backdrop { get; } = backdrop;

	public void Dispose() => source?.ReleaseFrame(Backdrop);
}
