using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class AppVolumeTests
{
	[Fact]
	public void BothSettingsAreOptInAndRoundTripIndependently()
	{
		var old = AppSettings.ParseStoredJson("{}")!;
		Assert.False(old.AppVolumeEnabled);
		Assert.False(old.TaskbarWheelSwitchWindows);
		foreach (bool enableVolume in new[] { true, false })
		{
			var configured = old with { AppVolumeEnabled = enableVolume, TaskbarWheelSwitchWindows = !enableVolume };
			var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(configured, AppJsonSerializerContext.Default.AppSettings))!;
			Assert.Equal(enableVolume, loaded.AppVolumeEnabled);
			Assert.Equal(!enableVolume, loaded.TaskbarWheelSwitchWindows);
		}
	}

	[Fact]
	public void RequiresExactExecutableOrPackagedIdentityAndUnambiguousSlot()
	{
		AppVolume[] apps = [new(21, @"D:\Apps\player.exe", "Player", new(0.6f, true)),
			new(22, "Family_123!Player", "Player", new(0.3f, false))];
		var running = new Dictionary<string, RunningApp>
		{
			["desktop"] = new("", "Player", @"d:\apps\PLAYER.EXE"),
			["wrong"] = new("", "Player", @"E:\Apps\player.exe"),
			["packaged"] = new("", "Player", @"shell:AppsFolder\Family_123!Player"),
			["sibling"] = new("", "Player", @"shell:AppsFolder\Family_123!Editor")
		};
		var aliases = new Dictionary<string, string> { ["desktop"] = "pinned" };
		var matches = TaskbarAppAudio.Match(apps, running, aliases)!;
		Assert.Equal(2, matches.Count);
		Assert.Equal(new TaskbarAppAudio(21, true), matches["pinned"]);
		Assert.Equal(new TaskbarAppAudio(22, false), matches["packaged"]);
		running["profile2"] = running["desktop"];
		Assert.DoesNotContain("pinned", TaskbarAppAudio.Match(apps, running, aliases)!.Keys);
		aliases["sibling"] = "packaged";
		Assert.Null(TaskbarAppAudio.Match(apps, running, aliases));
	}

	[Fact]
	public void WheelStepsUnmuteOnlyOnIncreaseAndClampToEndpoints()
	{
		Assert.Equal(new VolumeSnapshot(0.52f, false), AppVolume.Step(new(0.5f, true), 1));
		Assert.Equal(new VolumeSnapshot(0, true), AppVolume.Step(new(0.01f, true), -2));
		Assert.Equal(new VolumeSnapshot(1, false), AppVolume.Step(new(1, true), 1));
	}

	[Fact]
	public void OnlyLevelChangesCanReuseTheTaskbarBadgeSnapshot()
	{
		var app = new AppVolume(5, "player", "Player", new(0.5f, false));
		Assert.True(AppVolume.SameBadges([app], [app with { Volume = new(0.3f, false) }]));
		Assert.False(AppVolume.SameBadges([app], [app with { Volume = new(0.5f, true) }]));
		Assert.False(AppVolume.SameBadges([app], [app with { Id = 6 }]));
		Assert.False(AppVolume.SameBadges([app], []));
	}

	[Fact]
	public void MixerHitsFollowIdsAcrossSessionRemovalAndLeaveMasterIndependent()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { ReduceMotion = true };
		panel.SelectPanel(CardPanel.Controls);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var frame = new SKBitmap(480, 240);
		using var canvas = new SKCanvas(frame);
		var bounds = renderer.GetIslandBounds(panel, frame.Width);
		var controls = PanelContent.Empty.Controls with { Tiles = [ControlTile.Mute], Volume = new(0.53f, false) };
		void Draw(bool enabled, ControlListState list)
		{
			canvas.Clear(SKColors.Transparent);
			var content = PanelContent.Empty with { Controls = controls with { AppMixerEnabled = enabled }, ControlList = list };
			renderer.DrawFrame(canvas, 1f, frame.Width, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 1);
		}
		float left = bounds.Left + 144, width = bounds.Width - 160;
		float arrow = left + (width - 16) / 3 - 17;
		Hit At(float x, float y) => renderer.HitTest(x, bounds.Top + y);
		Draw(false, ControlListState.Empty);
		Assert.Equal(IslandHit.MuteToggle, At(arrow, 46).Kind);
		Draw(true, ControlListState.Empty);
		Assert.Equal(new Hit(IslandHit.ControlMore, (int)ControlListKind.AppMixer), At(arrow, 46));
		Assert.Equal(IslandHit.MuteToggle, At(left + 18, 46).Kind);
		var first = new ControlListRow("Browser") { Audio = new(13, "browser", "Browser", new(0.66f, false)) };
		var second = new ControlListRow("Player") { Audio = new(42, "player", "Player", new(0.2f, true)) };
		var mixer = new ControlListState(ControlListKind.AppMixer, "App mixer", [first, second], "", "Windows settings", 0);
		Draw(true, mixer);
		Assert.Equal(IslandHit.VolumeSlider, At(bounds.Left + 105, 68).Kind);
		Assert.Equal(new Hit(IslandHit.AppMute, 13), At(left + 14, 68));
		Assert.Equal(new Hit(IslandHit.AppVolumeSlider, 42), At(left + width * 0.6f, 102));
		Assert.True(IslandWindow.RequiresPointerCapture(IslandHit.AppVolumeSlider));
		Draw(true, mixer with { Rows = [second] });
		Assert.Equal(new Hit(IslandHit.AppMute, 42), At(left + 14, 68));
		Assert.Equal(-1, renderer.GetSliderValue(IslandHit.AppVolumeSlider, left, 0, 13));
		Assert.Equal(1, renderer.GetSliderValue(IslandHit.AppVolumeSlider, bounds.Right, 0, 42));
	}

	[Theory]
	[InlineData(IslandSide.Top)]
	[InlineData(IslandSide.Left)]
	public void VolumeHudShowsTheAppOnlyForAnAppRequest(IslandSide side)
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.SetSidePlacement(side == IslandSide.Left);
		panel.UpdateHud(true, HudKind.Volume);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true, Side = side, SideCenterY = 160, StageHeight = 320 };
		using var frame = new SKBitmap(480, 320);
		using var canvas = new SKCanvas(frame);
		using var icon = new SKBitmap(24, 24);
		icon.Erase(SKColors.Lime);
		using var image = SKImage.FromBitmap(icon);
		SKColor Draw(string? name, SKImage? appIcon)
		{
			canvas.Clear(SKColors.Transparent);
			var hud = new HudContent { Kind = HudKind.Volume, Volume = new(0.42f, true), VolumeAppName = name, VolumeAppIcon = appIcon };
			renderer.DrawFrame(canvas, 1, frame.Width, panel, MediaSnapshot.Empty, null, hud, PanelContent.Empty, DateTimeOffset.UnixEpoch, 1);
			var bounds = renderer.GetIslandBounds(panel, frame.Width);
			return side == IslandSide.Left ? frame.GetPixel((int)bounds.MidX, (int)(bounds.Top + bounds.Width / 2f))
				: frame.GetPixel((int)(bounds.Left + 25), (int)bounds.MidY);
		}
		Assert.Equal(SKColors.Lime, Draw("Player", image));
		Assert.NotEqual(SKColors.Lime, Draw(null, null));
	}

	[Fact]
	public void BadgePaintAndHitTargetAgreeAtScaledDpi()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var app = new TaskbarApp("a", "Player", null, [new(123, "a", "", false, false, false)], false);
		var scene = new TaskbarScene([app], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false)
		{
			AppAudio = new Dictionary<string, TaskbarAppAudio> { ["a"] = new(1, true) }
		};
		var layout = renderer.BuildArrangement(scene);
		const int width = 480, height = 64, scale = 2;
		using var frame = new SKBitmap(width * scale, height * scale);
		using var canvas = new SKCanvas(frame);
		renderer.DrawTaskbar(canvas, scale, width, height, scene, layout, layout.Width, TaskbarPointer.None);
		var placed = layout.Slots[1];
		int x = (int)((TaskbarOverlayRenderer.GetSlotOriginX(width, layout, scale) + placed.X) * scale);
		int y = (int)(TaskbarOverlayRenderer.GetBarBounds(width, height, layout.Width, scale).Top * scale);
		var slot = SKRectI.Create(x, y, (int)placed.Slot.Width * scale, (int)TaskbarOverlayRenderer.BarHeightDip * scale);
		Assert.False(TaskbarOverlayRenderer.HitsAppAudio(slot, new(slot.MidX, slot.MidY), scale));
		int red = 0;
		for (int i = x; i < slot.Right; i++)
		for (int j = y; j < slot.Bottom; j++)
		{
			var pixel = frame.GetPixel(i, j);
			if (pixel.Red - pixel.Green < 70) continue;
			Assert.True(TaskbarOverlayRenderer.HitsAppAudio(slot, new(i, j), scale));
			red++;
		}
		Assert.True(red > 20);
	}
}
