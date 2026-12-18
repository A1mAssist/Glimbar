using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App;

// One lazy snapshot per render pass. Preview and warm-up draws have their own lifetimes.
internal sealed class PanelFrame(Func<double, PanelContent> build)
{
	private PanelContent? _content;
	private double _now;
	private Action<SKCanvas>? _draw;
	private (IslandWindow Window, MediaSnapshot Media, SKImage? Artwork, HudContent Hud, DateTimeOffset Clock) _drawState;

	internal void Begin(double now)
	{
		_now = now;
		_content = null;
	}

	internal PanelContent Get() => _content ??= build(_now);

	internal void EnsureContent() => _content ??= build(_now);

	// RenderFrame calls draw synchronously. Reuse one delegate across monitors without
	// capturing a second copy of the entire panel or keeping artwork alive after a frame.
	internal void Present(IslandWindow window, MediaSnapshot media, SKImage? artwork, HudContent hud, DateTimeOffset clock)
	{
		_drawState = (window, media, artwork, hud, clock);
		try { window.RenderFrame(_draw ??= Draw); }
		finally { _drawState = default; }
	}

	private void Draw(SKCanvas canvas)
	{
		var (window, media, artwork, hud, clock) = _drawState;
		PanelContent content = Get();
		if (content.Idle.Face == IdleFaceKind.Pet && window.PetSession is { } pet)
		{
			PetPose pose = pet.Update(_now, !window.Renderer.ReduceMotion);
			content = content with { Idle = content.Idle with { Pose = pose } };
		}
		window.Renderer.DrawFrame(canvas, window.Scale, window.StageWidth, window.PanelController,
			media, artwork, hud, content, clock, _now);
	}

	// These pictures read the animation clock and renderer media only. Do not populate the
	// shared snapshot with partial data: another widget or monitor may still need it.
	internal PanelContent ForDesktop(WidgetTiles tile) =>
		tile is WidgetTiles.MusicCover or WidgetTiles.MusicRecord or WidgetTiles.Progress
			? PanelContent.Empty with { TimerNow = _now } : Get();
}
