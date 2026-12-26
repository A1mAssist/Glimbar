using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Connectivity;
using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class BluetoothControlsTests
{
	private static readonly PairedDevice Phones = new("classic", "Studio headphones", true, BatteryDevice.Audio, Guid.NewGuid(), true);

	[Fact]
	public void HeadphoneSwitchingIsIndependentOptInAndRoundTrips()
	{
		Assert.False(new AppSettings().AutoSwitchHeadphones);
		var old = AppSettings.ParseStoredJson("""{ "ShowBluetoothHud": true }""");
		Assert.NotNull(old);
		Assert.False(old.AutoSwitchHeadphones);
		var invalid = AppSettings.ParseStoredJson("""{ "AutoSwitchHeadphones": "true", "ShowBluetoothHud": false }""");
		Assert.NotNull(invalid);
		Assert.False(invalid.AutoSwitchHeadphones);
		var next = invalid with { AutoSwitchHeadphones = true };
		var restored = AppSettings.ParseStoredJson(JsonSerializer.Serialize(next, AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(restored);
		Assert.True(restored.AutoSwitchHeadphones);
		Assert.False(restored.ShowBluetoothHud);
	}

	[Fact]
	public async Task EndpointBurstsRefreshTheOpenListOnceAndNotAfterDisposal()
	{
		using var outputs = new AudioOutputService();
		int changes = 0;
		outputs.EndpointsChanged += () => changes++;
		var sound = SoundDispatcher.Instance;
		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		// No native enumerator: serialize the burst and its queued work on the sound thread.
		sound.Enqueue("test endpoint burst", () =>
		{
			outputs.OnDeviceAdded("stereo");
			outputs.OnDeviceRemoved("headset");
			outputs.OnDeviceStateChanged("stereo", NAudio.CoreAudioApi.DeviceState.Active);
			sound.Enqueue("test endpoint teardown", () =>
			{
				outputs.OnDeviceRemoved("stereo");
				outputs.Dispose();
				outputs.OnDeviceAdded("late");
				sound.Enqueue("finish endpoint test", done.SetResult);
			});
		});
		await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(1, changes);
	}

	[Fact]
	public void PairingUsesDeviceIdentityAndOnlyReportsLiveBatteryValues()
	{
		var sameName = new BluetoothDeviceInfo("other", Phones.Name, 3, true) { Container = Guid.NewGuid() };
		var le = new BluetoothDeviceInfo("le", "BLE", 82, true) { Container = Phones.Container };
		var row = ControlListCoordinator.BluetoothRow(Phones, [sameName, le], null, false);
		Assert.Equal(GlimbarLocalization.TranslateFormat("Connected · {0}%", 82), row.Detail);
		Assert.Equal(GlimbarLocalization.Translate("Disconnect"), row.Hover);
		Assert.False(row.OpensSettings);
		var unsupported = ControlListCoordinator.BluetoothRow(Phones with { Switchable = false }, [sameName, le with { Stale = true }], null, false);
		Assert.True(unsupported.OpensSettings);
		Assert.Equal(GlimbarLocalization.Translate("Connected"), unsupported.Detail);
		var disconnected = ControlListCoordinator.BluetoothRow(Phones with { Connected = false }, [le], null, false);
		Assert.Equal(GlimbarLocalization.Translate("Not connected"), disconnected.Detail);
		Assert.Equal(GlimbarLocalization.Translate("Connect"), disconnected.Hover);
	}

	[Fact]
	public void IslandRoutesBluetoothRowsAndSuppressesRepeatedRequestsWhilePending()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { ReduceMotion = true };
		panel.SelectPanel(CardPanel.Controls);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true, Theme = ThemePalette.Resolve("pureblack", "blue") };
		using var surface = SKSurface.Create(new SKImageInfo(480, 260));
		var content = PanelContent.Empty;
		content.Controls = content.Controls with { Bluetooth = true, BluetoothAvailable = true };
		void Draw() => renderer.DrawFrame(surface.Canvas, 1, 480, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 1);
		Draw();
		var bounds = renderer.GetIslandBounds(panel, 480);
		Assert.Equal(new Hit(IslandHit.ControlMore, (int)ControlListKind.Bluetooth), renderer.HitTest(bounds.Left + 210, bounds.Top + 46));
		var keyboard = new PairedDevice("keyboard", "Keyboard", true, BatteryDevice.Keyboard, Guid.Empty);
		var buds = Phones with { Name = "Wireless earbuds", Connected = false };
		var rows = new[]
		{
			ControlListCoordinator.BluetoothRow(Phones, [new BluetoothDeviceInfo("classic", Phones.Name, 82, true)], null, false),
			ControlListCoordinator.BluetoothRow(keyboard, [], null, false),
			ControlListCoordinator.BluetoothRow(buds, [], null, false)
		};
		content.ControlList = new ControlListState(ControlListKind.Bluetooth, "Bluetooth", rows, "", "Windows settings", 0);
		Draw();
		Hit Row(int index) => renderer.HitTest(bounds.Right - 50, bounds.Top + 74 + 46 * index);
		for (int i = 0; i < rows.Length; i++) Assert.Equal(new Hit(IslandHit.ControlListRow, i), Row(i));
		rows[2] = ControlListCoordinator.BluetoothRow(buds, [], true, true);
		Assert.Equal(GlimbarLocalization.Translate("Connecting…"), rows[2].Detail);
		Draw();
		Assert.NotEqual(IslandHit.ControlListRow, Row(2).Kind);
	}
}
