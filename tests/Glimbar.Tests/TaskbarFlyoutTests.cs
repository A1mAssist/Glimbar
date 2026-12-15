using Glimbar.App;
using Glimbar.Configuration;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarFlyoutTests
{
	[Fact]
	public void MissingImagePreservesIdentityAndRunningState()
	{
		var icon = IslandController.CreateFlyoutIcon(new("mail", "Mail", null, true), IconFlyoutKind.Apps, 24);
		Assert.Equal("mail", icon.Key);
		Assert.Equal("Mail", icon.Name);
		Assert.True(icon.Running);
		Assert.Null(icon.Pixels);
		Assert.Equal(0, icon.Size);
	}

	[Fact]
	public void AppIconRetainsItsWidthAndCentersPixelsWithTransparentPadding()
	{
		using var bitmap = new SKBitmap(4, 2);
		bitmap.Erase(SKColors.Red);
		using var image = SKImage.FromBitmap(bitmap);
		var icon = IslandController.CreateFlyoutIcon(new("mail", "Mail", image, false), IconFlyoutKind.Apps, 16);
		Assert.Equal(4, icon.Size);
		Assert.False(icon.Pale);
		Assert.NotNull(icon.Pixels);
		Assert.Equal(64, icon.Pixels.Length);
		Assert.Equal(new byte[16], icon.Pixels[..16]);
		Assert.Equal(new byte[] { 0, 0, 255, 255 }, icon.Pixels[16..20]);
		Assert.Equal(new byte[16], icon.Pixels[48..]);
	}

	[Fact]
	public void TrayIconUsesTheMonitorPixelSize()
	{
		using var bitmap = new SKBitmap(32, 32);
		bitmap.Erase(SKColors.Blue);
		using var image = SKImage.FromBitmap(bitmap);
		var icon = IslandController.CreateFlyoutIcon(new("mail", "Mail", image, false), IconFlyoutKind.TrayIcons, 24);
		Assert.Equal(24, icon.Size);
		Assert.Equal(24 * 24 * 4, icon.Pixels?.Length);
	}
}
