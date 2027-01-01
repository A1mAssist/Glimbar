using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

[Collection("Settings language")]
public sealed class NotificationsCardBehaviorTests
{
	[Theory]
	[InlineData("black", true)]
	[InlineData("purewhite", true)]
	[InlineData("glass", false)]
	public void EveryCardRegistersThemedTooltipsWithBoundedWrappedText(string surface, bool menu) => RunSta(() =>
	{
		foreach (var kind in Enum.GetValues<TrayCardKind>())
		{
			var card = new TrayCardView(ThemePalette.Resolve(surface, "lilac"), kind, new WindowIconService(), () => { }, menu);
			var tip = new ToolTip
			{
				Style = Assert.IsType<Style>(card.Resources[typeof(ToolTip)]),
				Content = string.Concat(Enumerable.Repeat("通知提示 · Long notification tooltip text. ", 15))
			};
			Arrange(tip);
			var text = Assert.Single(Visuals(tip).OfType<TextBlock>());
			Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
			Assert.InRange(tip.ActualWidth, 100, 420);
			Assert.True(text.ActualHeight > 30);
			var border = Assert.Single(Visuals(tip).OfType<Border>());
			Assert.Equal(new CornerRadius(8), border.CornerRadius);
			var background = Assert.IsType<SolidColorBrush>(border.Background).Color;
			Assert.Equal(surface == "purewhite", background.R > 127);
			var bitmap = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth), (int)Math.Ceiling(tip.ActualHeight), 96, 96, PixelFormats.Pbgra32);
			bitmap.Render(tip);
			var pixel = new byte[4];
			bitmap.CopyPixels(new Int32Rect(4, 4, 1, 1), pixel, 4, 0);
			Assert.Equal(background.R, pixel[2]);
			Assert.Equal(255, pixel[3]);
			var custom = new Border { Width = 24, Height = 24 };
			tip.Content = custom;
			Arrange(tip);
			Assert.Contains(custom, Visuals(tip));
			card.Release();
		}
	});

	[Theory]
	[InlineData("en")]
	[InlineData("zh-Hans")]
	public void GearOpensGlimbarPreferencesAndWindowsRulesRemainAnExplicitSecondaryAction(string language) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			WithNotifications(notices =>
			{
				int dismissed = 0, opened = 0;
				var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => dismissed++);
				card.BuildNotifications(notices, () => { Assert.Equal(1, dismissed); opened++; });
				Arrange(card);
				string name = TrayCardView.L("Glimbar 通知设置", "Glimbar notification settings");
				var heading = Assert.IsType<DockPanel>(card.Body.Children[0]);
				Click(Assert.Single(heading.Children.OfType<Border>(), b => AutomationProperties.GetName(b) == name && Equals(b.ToolTip, name)));
				Assert.Equal(1, opened);
				card.Release();
			});
			string? uri = null;
			int managed = 0;
			var quiet = new TrayCardView(ThemePalette.Resolve("purewhite", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => { });
			var update = quiet.QuietControls(_ => false, () => managed++, value => uri = value);
			var rules = Assert.Single(Visuals(quiet).OfType<Border>(), b => b.ToolTip != null);
			Assert.Equal(TrayCardView.L("Windows 规则", "Windows rules"), Assert.IsType<TextBlock>(rules.Child).Text);
			Assert.Equal(TrayCardView.L("Windows 勿扰自动规则", "Windows do not disturb automatic rules"), AutomationProperties.GetName(rules));
			foreach (var state in new (bool? On, bool Managed)[] { (false, false), (null, false), (true, true) })
			{
				update(state.On, state.Managed);
				Arrange(quiet);
				Assert.Equal(Visibility.Visible, rules.Visibility);
				Assert.InRange(rules.TranslatePoint(default, quiet).X + rules.ActualWidth, 0, quiet.Width);
				var footer = Assert.Single(quiet.Body.Children.OfType<Border>());
				foreach (var text in Visuals(footer).OfType<TextBlock>())
					Assert.InRange(text.TranslatePoint(default, footer).Y + text.ActualHeight, 0, footer.ActualHeight);
			}
			Assert.Null(uri);
			Click(rules);
			Assert.Equal(ShellPanelLauncher.IsWindows11OrLater() ? "ms-settings:notifications" : "ms-settings:quiethours", uri);
			Assert.Equal(0, managed);
			quiet.Release();
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void LocalIconsMatchToastSlotsAndReuseTheirConversionWhenGroupsChange() => RunSta(() => WithNotifications(notices =>
	{
		using var pixels = new SKBitmap(16, 16, SKColorType.Bgra8888, SKAlphaType.Premul);
		pixels.Erase(new SKColor(30, 190, 70));
		using var image = SKImage.FromBitmap(pixels);
		notices.Enqueue(new NotificationItem(1, "WeChat", "chat", "WeChat", "First", image));
		notices.Enqueue(new NotificationItem(2, "WeChat", "chat", "WeChat", "Second", image));
		notices.Enqueue(new NotificationItem(3, "No icon", "none", "No icon", "Text only", null));
		notices.ApplyWindowsFeed([new(4, 100, "test/Windows", "Windows toast", "Title", "Body")], 1, mirror: false);
		var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => throw new InvalidOperationException("Activated a row"));
		card.BuildNotifications(notices, () => { });
		Arrange(card);
		Border Row(string prefix) => Assert.Single(Visuals(card.Scroll).OfType<Border>(), b => AutomationProperties.GetName(b).StartsWith(prefix, StringComparison.Ordinal));
		var local = Assert.Single(Visuals(Row("WeChat  ·  ")).OfType<Image>());
		var toast = Assert.Single(Visuals(Row("Windows toast  ·  ")).OfType<Image>());
		Assert.Equal((toast.Width, toast.Height, toast.Margin), (local.Width, local.Height, local.Margin));
		Assert.Equal((22d, 22d, Visibility.Visible), (local.Width, local.Height, local.Visibility));
		var source = Assert.IsAssignableFrom<BitmapSource>(local.Source);
		Assert.True(source.IsFrozen);
		var color = new byte[4];
		source.CopyPixels(new Int32Rect(0, 0, 1, 1), color, 4, 0);
		Assert.Equal(new byte[] { 70, 190, 30, 255 }, color);
		Assert.Equal(Visibility.Collapsed, Assert.Single(Visuals(Row("No icon  ·  ")).OfType<Image>()).Visibility);
		Click(Row(TrayCardView.L("展开", "Expand") + " · WeChat"));
		Arrange(card);
		Assert.Same(source, Assert.Single(Visuals(Row(TrayCardView.L("收起", "Collapse") + " · WeChat")).OfType<Image>()).Source);
		Click(Row(TrayCardView.L("收起", "Collapse") + " · WeChat"));
		Arrange(card);
		Assert.Same(source, Assert.Single(Visuals(Row("WeChat  ·  ")).OfType<Image>()).Source);
		notices.Queue.Refresh();
		card.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
		Arrange(card);
		Assert.Same(source, Assert.Single(Visuals(Row("WeChat  ·  ")).OfType<Image>()).Source);
		card.Release();
	}));

	private static void WithNotifications(Action<NotificationCoordinator> check)
	{
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])));
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		check(notices);
	}

	private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
	{
		yield return root;
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			foreach (var child in Visuals(VisualTreeHelper.GetChild(root, i))) yield return child;
	}

	private static void Arrange(FrameworkElement element)
	{
		element.Measure(new Size(double.IsNaN(element.Width) ? double.PositiveInfinity : element.Width, double.PositiveInfinity));
		element.Arrange(new Rect(element.DesiredSize));
		element.UpdateLayout();
	}

	private static void Click(UIElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

	private static void RunSta(Action check)
	{
		Exception? failure = null;
		Thread thread = new(() => { try { check(); } catch (Exception error) { failure = error; } });
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
	}
}
