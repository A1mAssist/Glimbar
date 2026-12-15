using System.Reflection;
using System.Windows.Threading;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class DrawerRefreshTests
{
	[Fact]
	public async Task KeepOpenSchedulesOneFrameWithoutAPlayingAnimationOrPointerMove()
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		using var drawer = new PhoneDrawerWidget(() => PhoneViewSnapshot.Empty, () => { }, () => { }, 300);
		var queued = typeof(DesktopWidgetWindow).GetField("_renderQueued", flags)!;
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			// Supply the hit region without opening a real drawer or starting screen capture.
			typeof(DesktopWidgetWindow).GetField("_isOpen", flags)!.SetValue(drawer, true);
			var confirming = typeof(PhoneDrawerWidget).GetField("_showCloseConfirm", flags)!;
			confirming.SetValue(drawer, true);
			typeof(PhoneDrawerWidget).GetField("_primaryBounds", flags)!.SetValue(drawer, new SKRect(16, 450, 284, 484));
			typeof(PhoneDrawerWidget).GetField("_keepOpenBounds", flags)!.SetValue(drawer, new SKRect(16, 450, 146, 484));
			var click = typeof(PhoneDrawerWidget).GetMethod("HandleClick", flags)!.CreateDelegate<Func<PixelPoint, bool>>(drawer);
			int posts = 0;
			void Posted(object? sender, DispatcherHookEventArgs args) => posts++;
			var hooks = Dispatcher.CurrentDispatcher.Hooks;
			hooks.OperationPosted += Posted;
			try
			{
				Assert.True(click(new PixelPoint { X = 50, Y = 465 }));
				Assert.Equal(1, posts);
				for (int i = 0; i < 30; i++) drawer.RequestRender();
				Assert.Equal(1, posts);
			}
			finally { hooks.OperationPosted -= Posted; }
			Assert.False((bool)confirming.GetValue(drawer)!);
			Assert.True(drawer.IsOpen());
			Assert.Equal(PhoneDrawerWidget.PhoneDrawerPart.Done, typeof(PhoneDrawerWidget).GetField("_hoveredPart", flags)!.GetValue(drawer));
			Assert.Equal(1, (int)queued.GetValue(drawer)!);
		});
		await UiDispatcher.Dispatcher.InvokeAsync(() => Assert.Equal(0, (int)queued.GetValue(drawer)!));
	}
}
