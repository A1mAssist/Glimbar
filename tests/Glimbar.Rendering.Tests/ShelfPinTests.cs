using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Runtime;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class ShelfPinTests
{
	private static AppSettings RoundTrip(AppSettings settings) =>
		AppSettings.ParseStoredJson(JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings))!;

	[Fact]
	public void OnlyExplicitPinsSurviveOptInAndRestoreDoesNotTriggerDropActions()
	{
		var legacy = AppSettings.ParseStoredJson("{}")!;
		Assert.True(legacy.SnapDesktopWidgets);
		Assert.False(legacy.RememberPinnedShelfItems);
		var file = typeof(ShelfPinTests).Assembly.Location;
		using var store = new RuntimeSettingsStore(legacy, () => throw new InvalidOperationException());
		using var shelf = new ShelfCoordinator(store, [], new Stopwatch(), null!, null!);
		shelf.WireBackgroundServices();
		shelf.AddPaths([file, AppContext.BaseDirectory]);
		shelf.SyncRenderedItems();
		shelf.HandleClick(null!, new Hit(IslandHit.ShelfPin, 0));
		Assert.Empty(store.PendingEdits);
		var enabled = legacy with { RememberPinnedShelfItems = true, SnapDesktopWidgets = false };
		shelf.ApplySettings(enabled);
		var saved = RoundTrip(RuntimeSettingsStore.DrainEdits(enabled, store.PendingEdits)!);
		Assert.False(saved.SnapDesktopWidgets);
		Assert.Equal(file, Assert.Single(saved.PinnedShelfPaths));
		using var restored = new ShelfService();
		restored.ItemsAdded += _ => Assert.Fail("Restoring a path must not simulate a drop.");
		restored.RestorePins(saved.PinnedShelfPaths);
		Assert.True(Assert.Single(restored.Items).IsPinned);
		Assert.False(ShelfService.CheckOriginal(restored.Items[0]).IsMissing);
		shelf.SyncRenderedItems();
		shelf.HandleClick(null!, new Hit(IslandHit.ShelfPin, 0));
		Assert.Empty(RuntimeSettingsStore.DrainEdits(saved, store.PendingEdits)!.PinnedShelfPaths);
		Assert.Empty(RoundTrip(saved with { RememberPinnedShelfItems = false }).PinnedShelfPaths);
	}

	[Fact]
	public void MissingPinsSurviveClearAndOverflowButCanBeRemovedExplicitly()
	{
		string original = Path.Combine(AppContext.BaseDirectory, "not-on-this-drive.txt");
		var paths = new[] { "", "relative", original, original.ToUpperInvariant() }
			.Concat(Enumerable.Range(0, 15).Select(i => original + i)).ToArray();
		var settings = RoundTrip(new AppSettings { RememberPinnedShelfItems = true, PinnedShelfPaths = paths });
		Assert.Equal(ShelfService.Capacity, settings.PinnedShelfPaths.Count);
		Assert.Equal(original, settings.PinnedShelfPaths[0]);
		using var shelf = new ShelfService();
		shelf.RestorePins(settings.PinnedShelfPaths);
		int skipped = 0;
		shelf.ItemsSkipped += count => skipped += count;
		shelf.AddPaths([AppContext.BaseDirectory]);
		Assert.Equal(1, skipped);
		shelf.Clear();
		Assert.Equal(ShelfService.Capacity, shelf.Items.Count);
		var before = shelf.Items;
		var checkedItems = before.Select(ShelfService.CheckOriginal).ToArray();
		shelf.UpdateAvailability(before, checkedItems);
		Assert.True(shelf.Items[0].IsMissing);
		var recovered = ShelfService.CheckOriginal(shelf.Items[0] with { Path = AppContext.BaseDirectory });
		Assert.True(recovered is { IsPinned: true, IsDirectory: true, IsMissing: false });
		shelf.RemoveAt(0);
		shelf.UpdateAvailability(before, checkedItems);
		Assert.DoesNotContain(original, shelf.PinnedPaths());
		shelf.AddPaths([AppContext.BaseDirectory]);
		Assert.True(shelf.Items[^1].IsDirectory);
		shelf.Clear();
		Assert.Equal(ShelfService.Capacity - 1, shelf.Items.Count);
	}

	[Fact]
	public void MissingPinHasItsOwnHitAndNeverRequestsAThumbnail()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { ReduceMotion = true, ShelfEnabled = true };
		panel.SelectPanel(CardPanel.Shelf);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		var item = new ShelfItem("Draft.png", "Draft.png", "PNG", false) { IsPinned = true, IsMissing = true };
		var folder = new ShelfItem("Project", "Project", "", true);
		var content = PanelContent.Empty with { Shelf = [item, folder], ShelfTabAvailable = true,
			ShelfThumbnail = _ => throw new InvalidOperationException("Missing file") };
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var image = new SKBitmap(440, 270);
		using var canvas = new SKCanvas(image);
		var bounds = renderer.GetIslandBounds(panel, 440);
		renderer.Pointer = new SKPoint(bounds.Left + 128, bounds.Top + 88);
		renderer.DrawFrame(canvas, 1, 440, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 1);
		using var png = image.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "shelf-preview.png"), png.ToArray());
		Assert.Equal(new Hit(IslandHit.ShelfPin, 0), renderer.HitTest(bounds.Left + 31, bounds.Top + 64));
		Assert.Equal(new Hit(IslandHit.ShelfItem, 0), renderer.HitTest(bounds.Left + 52, bounds.Top + 90));
		Assert.Equal(new Hit(IslandHit.ShelfPin, 1), renderer.HitTest(bounds.Left + 107, bounds.Top + 64));
		Assert.Equal(new Hit(IslandHit.ShelfRemove, 1), renderer.HitTest(bounds.Left + 158, bounds.Top + 60));
	}
}
