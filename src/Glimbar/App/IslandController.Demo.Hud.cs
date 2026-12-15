using System;
using System.Threading;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const string DemoMessage = "Are we still on for 7? I can bring the projector.";

	internal static HudKind GetDemoHudKind(string mode) => mode switch
	{
		"volume" => HudKind.Volume,
		"brightness" => HudKind.Brightness,
		"charging" => HudKind.Charging,
		"unplugged" => HudKind.Unplugged,
		"device" => HudKind.DeviceConnected,
		"notification" => HudKind.Notification,
		"welcome" => HudKind.Welcome,
		_ => HudKind.LowBattery
	};

	private void ShowDemoHud(HudKind kind)
	{
		if (kind == HudKind.DeviceConnected)
			ConnectDemoHeadphones();
		if (kind == HudKind.Notification)
			EnqueueDemoMessage(NoticeGlyph.None);

		RunAfterDelay(2000, () => ShowHud(kind, 6f));
	}

	private void ConnectDemoHeadphones() =>
		_connectedBluetoothDevice = new BluetoothDeviceInfo("demo", "Headphones", 82, true);

	private void EnqueueDemoMessage(NoticeGlyph glyph) =>
		EnqueueHudNotice(new NotificationItem(0, "Messages", "", "Sam", DemoMessage, null, glyph), null);

	private void PlayDemoHudTour()
	{
		ConnectDemoHeadphones();
		EnqueueDemoMessage(NoticeGlyph.Message);

		var tour = new DemoHudTour(ShowHud);
		Timer? timer = null;
		timer = new Timer(_ =>
		{
			if (tour.ShowNext() is int delayMs)
				timer?.Change(delayMs, Timeout.Infinite);
		}, null, DemoHudTour.InitialDelayMs, Timeout.Infinite);
		lock (_hudTimers)
			_hudTimers.Add(timer);
	}

	internal sealed class DemoHudTour(Action<HudKind, float, string> showHud)
	{
		internal const int InitialDelayMs = 8000;
		private static readonly (HudKind Kind, float Seconds)[] Steps =
		[
			(HudKind.Volume, 1.6f),
			(HudKind.Charging, 2.2f),
			(HudKind.DeviceConnected, 2.2f),
			(HudKind.Notification, 3f)
		];

		private int _nextStep;

		internal int? ShowNext()
		{
			if (_nextStep == Steps.Length)
				return null;

			var (kind, seconds) = Steps[_nextStep++];
			showHud(kind, seconds, "");
			return (int)(seconds * 1000f) + 900;
		}
	}
}
