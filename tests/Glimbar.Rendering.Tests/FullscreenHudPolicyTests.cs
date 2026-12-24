using Glimbar.Core.Notifications;
using Glimbar.Scene;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class FullscreenHudPolicyTests
{
	[Theory]
	[InlineData(HudKind.Volume)]
	[InlineData(HudKind.Brightness)]
	[InlineData(HudKind.MicMuted)]
	[InlineData(HudKind.MicLive)]
	[InlineData(HudKind.InputSwitch)]
	[InlineData(HudKind.LockKey)]
	[InlineData(HudKind.LowBattery)]
	[InlineData(HudKind.PeripheralLowBattery)]
	public void DirectFeedbackAlwaysOverridesFullscreen(HudKind kind)
	{
		Assert.True(FullscreenHudPolicy.CanOverrideFullscreen(kind, null, notificationsInFullscreen: false));
	}

	[Theory]
	[InlineData(HudKind.Notification)]
	[InlineData(HudKind.Reminder)]
	[InlineData(HudKind.TimerDone)]
	public void AlertsRequireNotificationsInFullscreen(HudKind kind)
	{
		NotificationSourceKind? source = kind == HudKind.Notification ? NotificationSourceKind.System : null;
		Assert.False(FullscreenHudPolicy.CanOverrideFullscreen(kind, source, notificationsInFullscreen: false));
		Assert.True(FullscreenHudPolicy.CanOverrideFullscreen(kind, source, notificationsInFullscreen: true));
	}

	[Theory]
	[InlineData(NotificationSourceKind.Internal)]
	[InlineData(NotificationSourceKind.Script)]
	[InlineData(NotificationSourceKind.Agent)]
	[InlineData(NotificationSourceKind.Reminder)]
	[InlineData(null)]
	public void InternalNotificationSourcesNeverOverrideFullscreen(NotificationSourceKind? source)
	{
		Assert.False(FullscreenHudPolicy.CanOverrideFullscreen(HudKind.Notification, source, notificationsInFullscreen: true));
	}

	[Theory]
	[InlineData(HudKind.Charging)]
	[InlineData(HudKind.Unplugged)]
	[InlineData(HudKind.DeviceConnected)]
	[InlineData(HudKind.DeviceDisconnected)]
	[InlineData(HudKind.UsbDevice)]
	[InlineData(HudKind.Copied)]
	[InlineData(HudKind.DownloadDone)]
	[InlineData(HudKind.Color)]
	[InlineData(HudKind.Welcome)]
	public void BackgroundHudKindsStayHiddenInFullscreen(HudKind kind)
	{
		Assert.False(FullscreenHudPolicy.CanOverrideFullscreen(kind, null, notificationsInFullscreen: true));
	}
}
