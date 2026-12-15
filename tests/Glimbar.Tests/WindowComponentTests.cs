using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Glimbar.App;
using Glimbar.Rendering;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class WindowComponentTests
{
	[Fact]
	public async Task SliderPeerUsesTheSameBoundedIntegerValueAsTheControl()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var slider = new CompactSlider(120, -20, 100);
			var changes = new List<int>();
			slider.ValueChanged += changes.Add;
			var peer = UIElementAutomationPeer.CreatePeerForElement(slider);
			Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
			var range = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));
			Assert.Equal((-20d, 100d, 1d, 10d), (range.Minimum, range.Maximum, range.SmallChange, range.LargeChange));
			Assert.False(range.IsReadOnly);
			Assert.Equal(100d, range.Value);
			range.SetValue(24.8);
			range.SetValue(25);
			Assert.Equal(25, slider.Value);
			slider.Value = -100;
			Assert.Equal(-20d, range.Value);
			foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, 100.1, -21 })
				Assert.Throws<ArgumentOutOfRangeException>(() => range.SetValue(invalid));
			slider.IsEnabled = false;
			Assert.False(peer.IsEnabled());
			Assert.True(range.IsReadOnly);
			Assert.Throws<ElementNotEnabledException>(() => range.SetValue(5));
			Assert.Equal(new[] { 25, -20 }, changes);
		});
	}

	[Fact]
	public async Task SwitchPeerHonoursSilentSyncAndDisabledState()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var toggle = new ToggleSwitch(false);
			var changes = new List<bool>();
			toggle.Toggled += changes.Add;
			var peer = UIElementAutomationPeer.CreatePeerForElement(toggle);
			var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
			Assert.Equal(ToggleState.Off, provider.ToggleState);
			provider.Toggle();
			Assert.Equal(ToggleState.On, provider.ToggleState);
			toggle.SetChecked(false, false);
			Assert.Equal(ToggleState.Off, provider.ToggleState);
			toggle.IsEnabled = false;
			Assert.False(peer.IsEnabled());
			Assert.Throws<ElementNotEnabledException>(provider.Toggle);
			Assert.True(Assert.Single(changes));
		});
	}

	[Fact]
	public async Task SliderClampsBeforeRaisingChangesAndToggleSyncIsSilent()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var slider = new CompactSlider(0, -100, 100);
			var values = new List<int>();
			slider.ValueChanged += values.Add;
			slider.Value = 101;
			slider.Value = 100;
			slider.Value = -200;
			slider.Value = 0;
			Assert.Equal(new[] { 100, -100, 0 }, values);
			var toggle = new ToggleSwitch(false);
			var changes = new List<bool>();
			toggle.Toggled += changes.Add;
			toggle.SetChecked(true, false);
			Assert.True(toggle.IsOn);
			Assert.Empty(changes);
			toggle.IsChecked = false;
			Assert.False(Assert.Single(changes));
		});
	}

	[Fact]
	public void NativeFieldsMatchTheOlePointAndPdhArrayLayouts()
	{
		Assert.Equal(8, Marshal.SizeOf<NativePoint>());
		Assert.Equal(0, Marshal.OffsetOf<NativePoint>(nameof(NativePoint.X)).ToInt32());
		Assert.Equal(4, Marshal.OffsetOf<NativePoint>(nameof(NativePoint.Y)).ToInt32());
		Assert.Equal(24, Marshal.SizeOf<PdhCounterEntry>());
		Assert.Equal(0, Marshal.OffsetOf<PdhCounterEntry>(nameof(PdhCounterEntry.Name)).ToInt32());
		Assert.Equal(8, Marshal.OffsetOf<PdhCounterEntry>(nameof(PdhCounterEntry.Value)).ToInt32());
		Assert.Equal(8, Marshal.OffsetOf<PdhDoubleValue>(nameof(PdhDoubleValue.Data)).ToInt32());
		Assert.Equal(24, Marshal.SizeOf<Win32NativeApi.MouseTrackingRequest>());
		Assert.Equal(8, Marshal.OffsetOf<Win32NativeApi.MouseTrackingRequest>(nameof(Win32NativeApi.MouseTrackingRequest.Window)).ToInt32());
		Assert.Equal(16, Marshal.OffsetOf<Win32NativeApi.MouseTrackingRequest>(nameof(Win32NativeApi.MouseTrackingRequest.HoverTime)).ToInt32());
	}

	[Fact]
	public async Task PickerRendersAPremultipliedWheelAndOnlyNotifiesOnSelection()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var selections = new List<string>();
			var picker = new ColorWheelPicker("#000000", Brushes.White, new FontFamily("Segoe UI"), selections.Add);
			var wheel = Assert.IsType<Canvas>(picker.Children[0]);
			var image = Assert.IsType<Image>(wheel.Children[0]);
			var overlay = Assert.IsType<Ellipse>(wheel.Children[1]);
			var knob = Assert.IsType<Ellipse>(wheel.Children[2]);
			var slider = Assert.IsType<Canvas>(picker.Children[1]);
			var label = Assert.IsType<TextBlock>(picker.Children[2]);
			Assert.Empty(selections);
			Assert.Equal("#000000", label.Text);
			Assert.Equal(1, overlay.Opacity);
			Assert.Equal(148, wheel.Width);
			var bitmap = Assert.IsType<WriteableBitmap>(image.Source);
			Assert.True(bitmap.IsFrozen);
			Assert.Equal(PixelFormats.Pbgra32, bitmap.Format);
			Assert.Equal((296, 296), (bitmap.PixelWidth, bitmap.PixelHeight));
			var pixel = new byte[4];
			bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
			Assert.Equal(0, pixel[3]);
			bitmap.CopyPixels(new Int32Rect(148, 148, 1, 1), pixel, 4, 0);
			Assert.All(pixel, channel => Assert.InRange(channel, (byte)253, (byte)255));
			bitmap.CopyPixels(new Int32Rect(295, 148, 1, 1), pixel, 4, 0);
			Assert.Equal(127, pixel[3]);
			Assert.Equal(pixel[3], pixel[2]);

			picker.UpdateFromWheelPoint(new Point(200, 74));
			Assert.Equal(0, overlay.Opacity);
			Assert.Equal(140, Canvas.GetLeft(knob));
			Assert.Equal(66, Canvas.GetTop(knob));
			picker.UpdateFromValuePoint(new Point(74, 0));
			Assert.Equal(0.5, overlay.Opacity);
			picker.UpdateFromWheelPoint(new Point(74, 74));
			Assert.Equal("#808080", label.Text);
			picker.UpdateFromValuePoint(new Point(-1, 0));
			Assert.Equal(-8, Canvas.GetLeft(slider.Children[1]));
			picker.UpdateFromValuePoint(new Point(151, 0));
			Assert.Equal(140, Canvas.GetLeft(slider.Children[1]));
			Assert.Equal(new[] { "#FF0000", "#800000", "#808080", "#000000", "#FFFFFF" }, selections);
		});
	}

	[Fact]
	public async Task ChromaPresentsConsecutiveFramesOnTheDispatcherAndKeepsTheFullSizeRim()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			var border = new Border { Background = Brushes.Black };
			var finish = ChromaFinish.Chroma.WithExtendedHold();
			Assert.Null(ChromaWindowSurface.ChromaSurfaceFrame.Create(border, finish, (0, 35, 8, 1.5)));
			Assert.Same(Brushes.Black, border.Background);
			var frame = ChromaWindowSurface.ChromaSurfaceFrame.Create(border, finish, (67, 35, 8, 1.5));
			Assert.NotNull(frame);
			var brush = Assert.IsType<DrawingBrush>(border.Background);
			Assert.Equal(new Rect(0, 0, 67, 35), brush.Viewbox);
			var layers = Assert.IsType<DrawingGroup>(brush.Drawing);
			var flow = Assert.IsType<ImageDrawing>(layers.Children[0]);
			var rim = Assert.IsType<ImageDrawing>(layers.Children[1]);
			var bitmap = Assert.IsType<WriteableBitmap>(flow.ImageSource);
			Assert.Equal((23, 12), (bitmap.PixelWidth, bitmap.PixelHeight));
			Assert.Equal(new Rect(0, 0, 69, 36), flow.Rect);
			Assert.True(rim.ImageSource.IsFrozen);
			Assert.Equal(brush.Viewbox, rim.Rect);

			for (int pass = 0; pass < 2; pass++)
			{
				var presented = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
				void OnPresented(object? sender, EventArgs args) => presented.TrySetResult(Thread.CurrentThread);
				bitmap.Changed += OnPresented;
				frame.QueueNextFrame();
				Assert.Same(border.Dispatcher.Thread, await presented.Task.WaitAsync(TimeSpan.FromSeconds(5)));
				bitmap.Changed -= OnPresented;
			}
			Assert.Same(brush, border.Background);
		}).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
	}

	[Fact]
	public void MissingWindowHasNoProcessOrOwner()
	{
		Assert.Equal("? ()", ShellWindowWatcher.DescribeWindow(0));
		Assert.Equal(string.Empty, TaskbarActivator.GetProcessName(0));
		Assert.False(TaskbarActivator.IsTaskbarProcess(0));
		Assert.False(TaskbarActivator.IsForeignProcessWindow(0));
		Assert.False(TaskbarActivator.IsAncestorOrSelf(0, 0));
	}

	[Fact]
	public async Task TaskbarRecognizesOurHiddenWindowAndPostsMinimizeWithoutTakingFocus()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			using var source = new HwndSource(new HwndSourceParameters("Taskbar window test", 40, 30) { WindowStyle = 0 });
			using var process = Process.GetCurrentProcess();
			Assert.StartsWith($"{process.ProcessName} (HwndWrapper[", ShellWindowWatcher.DescribeWindow(source.Handle));
			Assert.Equal(process.ProcessName, TaskbarActivator.GetProcessName(source.Handle));
			Assert.False(TaskbarActivator.IsForeignProcessWindow(source.Handle));
			Assert.True(TaskbarActivator.IsAncestorOrSelf(source.Handle, source.Handle));
			var command = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
			source.AddHook((nint window, int message, nint wParam, nint lParam, ref bool handled) =>
			{
				if (message == 0x0112)
				{
					handled = true;
					command.TrySetResult(wParam);
				}
				return 0;
			});
			TaskbarActivator.RestoreAndFocusPopup(source.Handle, 0);
			Assert.Equal((nint)0xF020, await command.Task.WaitAsync(TimeSpan.FromSeconds(5)));
		}).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(10));
	}
}
