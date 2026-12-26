using System.IO;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class PetFeedbackTests
{
	[Theory]
	[InlineData(HudKind.UsbDevice, PetEffect.Device)]
	[InlineData(HudKind.DeviceConnected, PetEffect.Device)]
	[InlineData(HudKind.DeviceDisconnected, PetEffect.Device)]
	[InlineData(HudKind.TimerDone, PetEffect.Completed)]
	[InlineData(HudKind.DownloadDone, PetEffect.Completed)]
	[InlineData(HudKind.Notification, PetEffect.AlertMark)]
	[InlineData(HudKind.Volume, PetEffect.None)]
	public void OnlyRelevantHudsPromptAReaction(HudKind hud, PetEffect effect) =>
		Assert.Equal(effect, IdleFaceCoordinator.ReactionFor(hud));

	[Theory]
	[InlineData(PetEffect.Device)]
	[InlineData(PetEffect.Completed)]
	public void RestingPetUsesTheActualTrackAndDrawsFeedback(PetEffect effect)
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.SetIdleWidth(200);
		panel.SetAnimateIdleFace(true);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { Theme = ThemePalette.Resolve("black", "blue") };
		var pet = new PetSession(PetKind.Fox);
		pet.Notify(0, effect);
		var content = PanelContent.Empty with { Idle = new IdleShow(IdleFaceKind.Pet, PetKind.Fox,
			pet.Update(0.25), "Maple", "ginger") };
		using var image = new SKBitmap(880, 180);
		using var canvas = new SKCanvas(image);
		renderer.DrawFrame(canvas, 2, 440, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 0.25);
		using var png = image.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, $"pet-{effect}.png"), png.ToArray());
		var bounds = renderer.GetIslandBounds(panel, 440);
		Assert.True(renderer.PetHitAvailable);
		Assert.True(renderer.PetTarget(new SKPoint(bounds.Left, bounds.Bottom)) < 0);
		Assert.True(renderer.PetTarget(new SKPoint(bounds.Right, bounds.Bottom)) > 1);
		Assert.Contains(image.Pixels, pixel => effect == PetEffect.Device
			? pixel.Blue > 200 && pixel.Red < 90 : pixel.Green > 160 && pixel.Red < 100 && pixel.Blue < 150);
		renderer.ReduceMotion = true;
		Assert.Null(renderer.PetTarget(new SKPoint(bounds.Left, bounds.Bottom)));
	}
}
