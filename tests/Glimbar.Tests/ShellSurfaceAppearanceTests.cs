using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class ShellSurfaceAppearanceTests
{
	private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;

	private static void ApplyTheme(AppSettings settings) =>
		typeof(IslandWindowHost).GetMethod("ApplyThemeSettings", Static)!.Invoke(null, [settings]);

	private static void Save(FrameworkElement element, string filename)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory) return;
		Directory.CreateDirectory(directory);
		var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight),
			96, 96, PixelFormats.Pbgra32);
		bitmap.Render(element);
		var encoder = new PngBitmapEncoder();
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		using var stream = File.Create(Path.Combine(directory, filename));
		encoder.Save(stream);
	}

	[Fact]
	public async Task TrayMenuCard_UsesANeutralSurfaceLiftedOffThePillAndCompactRows()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			string language = GlimbarLocalization.CurrentLanguage.Code;
			try
			{
				GlimbarLocalization.SetLanguage("zh-Hans");
				ApplyTheme(new AppSettings { Surface = "black", Accent = "lilac", ReduceMotion = true, Language = "zh-Hans" });
				var items = new List<TrayMenuItem>
				{
					new(1, "任务管理器"),
					new(2, "终端"),
					TrayMenuItem.Separator,
					new(3, "Windows 设置", true),
					new(4, "文件资源管理器"),
					new(5, "更多工具…")
				};
				Border card = IslandWindowHost.CreateTrayMenuCard(items, false, 520, 600, (_, _) => { });
				card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				card.Arrange(new Rect(new Point(), card.DesiredSize));
				card.UpdateLayout();

				Assert.IsType<LinearGradientBrush>(card.Background);
				var plate = Assert.IsType<LinearGradientBrush>(card.Background);
				// Black is #0B0B0C (11, 11, 12); the card sits just above it and keeps no accent tint.
				Assert.Equal(Color.FromRgb(29, 29, 30), plate.GradientStops[0].Color);
				Assert.Equal(Color.FromRgb(20, 20, 21), plate.GradientStops[1].Color);
				var border = Assert.IsType<SolidColorBrush>(card.BorderBrush);
				Assert.Equal(Color.FromArgb(26, 239, 237, 232), border.Color);
				Assert.Equal(new CornerRadius(12.0), card.CornerRadius);
				Assert.Equal(1.0, card.BorderThickness.Left);
				var scroll = Assert.IsType<Widgets.WheelScrollViewer>(card.Child);
				Assert.Equal(ScrollBarVisibility.Hidden, scroll.VerticalScrollBarVisibility);
				var stack = Assert.IsType<StackPanel>(scroll.Content);
				Assert.Equal(new Thickness(6.0), stack.Margin);
				var rows = stack.Children.OfType<Border>().Where(row => double.IsNaN(row.Height)).ToList();
				Assert.Equal(5, rows.Count);
				Assert.All(rows, row =>
				{
					Assert.Equal(new CornerRadius(8.0), row.CornerRadius);
					Assert.Equal(new Thickness(6.0, 6.5, 12.0, 6.5), row.Padding);
				});
				Grid checkedContent = Assert.IsType<Grid>(rows[2].Child);
				TextBlock label = checkedContent.Children.OfType<TextBlock>().Single(text => text.Text == "Windows 设置");
				FrameworkElement checkMark = checkedContent.Children.OfType<FrameworkElement>().Single(child => Grid.GetColumn(child) == 2);
				System.Windows.Shapes.Rectangle accentBar = checkedContent.Children.OfType<System.Windows.Shapes.Rectangle>().Single(shape => Grid.GetColumn(shape) == 0);
				Assert.Equal(new[] { 3.0, 6.0, 16.0, 5.0 }, checkedContent.ColumnDefinitions.Take(4).Select(column => column.Width.Value).ToArray());
				Assert.Equal(0, Grid.GetColumn(accentBar));
				Assert.Equal(2, Grid.GetColumn(checkMark));
				Assert.Equal(4, Grid.GetColumn(label));
				Assert.IsType<System.Windows.Shapes.Rectangle>(checkMark);
				Assert.Equal(12.0, checkMark.Width);
				Assert.Equal(12.0, checkMark.Height);
				Save(card, "tray-menu-card-dark.png");
			}
			finally
			{
				GlimbarLocalization.SetLanguage(language);
			}
		});
	}

	[Fact]
	public async Task TrayMenuCard_OnlyMenusWithTogglesReserveTheCheckGutter()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			string language = GlimbarLocalization.CurrentLanguage.Code;
			try
			{
				GlimbarLocalization.SetLanguage("zh-Hans");
				ApplyTheme(new AppSettings { Surface = "black", Accent = "lilac", ReduceMotion = true, Language = "zh-Hans" });
				var actionItems = new List<TrayMenuItem>
				{
					new(1, "新建窗口"),
					new(2, "结束进程")
				};
				Border actionCard = IslandWindowHost.CreateTrayMenuCard(actionItems, false, 520, 600, (_, _) => { });
				actionCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				actionCard.Arrange(new Rect(new Point(), actionCard.DesiredSize));
				actionCard.UpdateLayout();
				var actionStack = Assert.IsType<StackPanel>(Assert.IsType<Widgets.WheelScrollViewer>(actionCard.Child).Content);
				var actionGrid = Assert.IsType<Grid>(Assert.IsType<Border>(actionStack.Children[0]).Child);
				Assert.Equal(new[] { 3.0, 6.0 }, actionGrid.ColumnDefinitions.Take(2).Select(column => column.Width.Value).ToArray());
				Assert.Equal(GridUnitType.Star, actionGrid.ColumnDefinitions[2].Width.GridUnitType);
				Assert.Equal(3, actionGrid.ColumnDefinitions.Count);
				Assert.Equal(2, Grid.GetColumn(actionGrid.Children.OfType<TextBlock>().Single()));
				Assert.Equal(new Thickness(6.0, 6.5, 12.0, 6.5), Assert.IsType<Border>(actionStack.Children[0]).Padding);

				var toggleOff = new List<TrayMenuItem> { new(1, "显示秒数", false) };
				Border toggleCard = IslandWindowHost.CreateTrayMenuCard(toggleOff, false, 520, 600, (_, _) => { });
				toggleCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				toggleCard.Arrange(new Rect(new Point(), toggleCard.DesiredSize));
				toggleCard.UpdateLayout();
				var toggleStack = Assert.IsType<StackPanel>(Assert.IsType<Widgets.WheelScrollViewer>(toggleCard.Child).Content);
				var toggleGrid = Assert.IsType<Grid>(Assert.IsType<Border>(toggleStack.Children[0]).Child);
				Assert.Equal(new[] { 3.0, 6.0, 16.0, 5.0 }, toggleGrid.ColumnDefinitions.Take(4).Select(column => column.Width.Value).ToArray());
				Assert.Equal(4, Grid.GetColumn(toggleGrid.Children.OfType<TextBlock>().Single()));
				FrameworkElement hiddenCheck = toggleGrid.Children.OfType<FrameworkElement>().Single(child => Grid.GetColumn(child) == 2);
				Assert.Equal(0.0, hiddenCheck.Opacity);
			}
			finally
			{
				GlimbarLocalization.SetLanguage(language);
			}
		});
	}

	[Fact]
	public async Task StartMenuAvatarHost_RendersTheWindowsPictureAsACentredCircularBrush()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			ApplyTheme(new AppSettings { Surface = "black", Accent = "lilac", ReduceMotion = true });
			Grid avatar = IslandWindowHost.CreateAccountAvatarHost("Glimbar");
			avatar.Measure(new Size(28.0, 28.0));
			avatar.Arrange(new Rect(0.0, 0.0, 28.0, 28.0));
			avatar.UpdateLayout();
			Assert.Equal(28.0, avatar.Width);
			Assert.Equal(28.0, avatar.Height);
			Assert.Equal(2, avatar.Children.Count);
			var picture = avatar.Children[0] as Border;
			if (IslandWindowHost.LoadWindowsAccountPicture() is not null)
			{
				Assert.NotNull(picture);
				var brush = Assert.IsType<ImageBrush>(picture!.Background);
				Assert.Equal(Stretch.UniformToFill, brush.Stretch);
				Assert.Equal(AlignmentX.Center, brush.AlignmentX);
				Assert.Equal(AlignmentY.Center, brush.AlignmentY);
				Assert.NotNull(brush.ImageSource);
				Assert.Equal(new CornerRadius(14.0), picture.CornerRadius);
			}
			var host = new Grid
			{
				Width = 72.0,
				Height = 56.0,
				Background = new SolidColorBrush(Color.FromRgb(28, 28, 30))
			};
			host.Children.Add(avatar);
			host.Measure(new Size(72.0, 56.0));
			host.Arrange(new Rect(0.0, 0.0, 72.0, 56.0));
			host.UpdateLayout();
			Save(host, "start-avatar-preview.png");
		});
	}
}
