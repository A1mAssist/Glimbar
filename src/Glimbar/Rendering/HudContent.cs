using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

public record struct HudContent(HudKind kind, VolumeSnapshot volume, PowerSnapshot power, BrightnessSnapshot brightness, BluetoothDeviceInfo device, NotificationItem? Notification, string message = "", ScreenColor color = default(ScreenColor), LockChange lockChange = default(LockChange), int stackIndex = 0, int stackCount = 0)
{
	public HudKind Kind { get; set; } = kind;
	internal bool Suppressed { get; set; }

	public VolumeSnapshot Volume { get; set; } = volume;
	internal string? VolumeAppName { get; init; }
	internal SkiaSharp.SKImage? VolumeAppIcon { get; init; }

	public PowerSnapshot Power { get; set; } = power;

	public BrightnessSnapshot Brightness { get; set; } = brightness;

	public BluetoothDeviceInfo Device { get; set; } = device;

	public NotificationItem? Notification { get; set; } = Notification;

	public string Message { get; set; } = message;

	public ScreenColor Color { get; set; } = color;

	public LockChange Lock { get; set; } = lockChange;

	public int StackIndex { get; set; } = stackIndex;

	public int StackCount { get; set; } = stackCount;

	public string InputBadge { get; set; } = "";

	public void Deconstruct(
		out HudKind kind,
		out VolumeSnapshot volume,
		out PowerSnapshot power,
		out BrightnessSnapshot brightness,
		out BluetoothDeviceInfo device,
		out NotificationItem? notification,
		out string message,
		out ScreenColor color,
		out LockChange lockState,
		out int stackIndex,
		out int stackCount)
	{
		kind = Kind;
		volume = Volume;
		power = Power;
		brightness = Brightness;
		device = Device;
		notification = Notification;
		message = Message;
		color = Color;
		lockState = Lock;
		stackIndex = StackIndex;
		stackCount = StackCount;
	}
}
