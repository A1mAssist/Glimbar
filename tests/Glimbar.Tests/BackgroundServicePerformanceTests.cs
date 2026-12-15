using System.Diagnostics;
using System.IO;
using System.Reflection;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class BackgroundServicePerformanceTests(Xunit.Abstractions.ITestOutputHelper output)
{
	private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

	private long Measure(string name, int count, Action run)
	{
		for (int i = 0; i < 10; i++) run();
		var elapsed = new double[5];
		var allocated = new long[5];
		for (int sample = 0; sample < elapsed.Length; sample++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			long start = Stopwatch.GetTimestamp();
			for (int i = 0; i < count; i++) run();
			elapsed[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
			allocated[sample] = GC.GetAllocatedBytesForCurrentThread() - before;
		}
		Array.Sort(elapsed);
		Array.Sort(allocated);
		output.WriteLine($"{name}, median of 5 x {count}: {elapsed[2]:F3} ms, {allocated[2]} bytes");
		return allocated[2];
	}

	[Theory]
	[InlineData("zh-Hans")]
	[InlineData("en")]
	public void PhoneDrawerScanFrames(string language)
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		bool animations = LiquidMorphController.AnimationsEnabled;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			LiquidMorphController.AnimationsEnabled = true;
			using var preview = new PhonePreview();
			long bytes = Measure($"phone {language}", 30, preview.Draw);
			Assert.NotEqual(SKColors.Transparent, preview.Bitmap.GetPixel(150, 200));
			if (Environment.GetEnvironmentVariable("GLIMBAR_SERVICE_FRAMES") == "1")
			{
				using var png = preview.Bitmap.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, $"scan-{language}.png"), png.ToArray());
			}
			Assert.InRange(bytes, 0, 6_000);
		}
		finally
		{
			LiquidMorphController.AnimationsEnabled = animations;
			GlimbarLocalization.SetLanguage(previous);
		}
	}

	[Fact]
	public void DrawerContentAndHitRegionsFollowEachVisibleChange()
	{
		string language = GlimbarLocalization.CurrentLanguage.Code;
		string font = FontCatalog.FontOptions.Single(f => f.File == FontCatalog.SelectedFontFile).Key;
		try
		{
			GlimbarLocalization.SetLanguage("zh-Hans");
			FontCatalog.SelectFont("geist");
			using var preview = new PhonePreview();
			var drawer = preview.Drawer;
			var hit = typeof(PhoneDrawerWidget).GetMethod("HitTestPart", Instance)!.CreateDelegate<Func<PixelPoint, PhoneDrawerWidget.PhoneDrawerPart>>(drawer);
			var hover = typeof(PhoneDrawerWidget).GetMethod("OnPointerDown", Instance)!.CreateDelegate<Func<PixelPoint?, bool>>(drawer);
			var confirm = typeof(PhoneDrawerWidget).GetField("_showCloseConfirm", Instance)!;
			var done = new PixelPoint { X = 50, Y = 465 };
			var last = preview.Frame();
			void VerifyChange()
			{
				var next = preview.Frame();
				Assert.False(last.SequenceEqual(next));
				Assert.True(next.SequenceEqual(preview.Frame()));
				last = next;
			}

			Assert.Equal(PhoneDrawerWidget.PhoneDrawerPart.Done, hit(done));
			Assert.True(hover(done));
			VerifyChange();
			confirm.SetValue(drawer, true);
			VerifyChange();
			Assert.Equal(PhoneDrawerWidget.PhoneDrawerPart.KeepOpen, hit(done));
			Assert.Equal(PhoneDrawerWidget.PhoneDrawerPart.ConfirmClose, hit(new PixelPoint { X = 220, Y = 465 }));
			confirm.SetValue(drawer, false);
			VerifyChange();
			preview.Snapshot = preview.Snapshot with { Shelf = [] };
			VerifyChange();
			preview.Snapshot = preview.Snapshot with { State = preview.Snapshot.State with { ClipboardOnPhone = true } };
			VerifyChange();
			preview.Snapshot = preview.Snapshot with { State = preview.Snapshot.State with { Receiving = true } };
			VerifyChange();
			GlimbarLocalization.SetLanguage("en");
			VerifyChange();
			FontCatalog.SelectFont("inter");
			VerifyChange();
			typeof(PhoneDrawerWidget).GetField("_accentColor", Instance)!.SetValue(drawer, SKColors.Coral);
			VerifyChange();
			var window = typeof(DesktopWidgetWindow).GetProperty("DrawerWindow", Instance)!.GetValue(drawer);
			typeof(GlimbarDrawerWindow).GetProperty("Height")!.SetValue(window, 425);
			VerifyChange();
			Assert.Equal(PhoneDrawerWidget.PhoneDrawerPart.None, hit(done));
			typeof(GlimbarDrawerWindow).GetProperty("Dpi")!.SetValue(window, 120u);
			VerifyChange();
		}
		finally
		{
			FontCatalog.SelectFont(font);
			GlimbarLocalization.SetLanguage(language);
		}
	}

	[Fact]
	public void ScanningStopsWhenStaticAndResumesAtTheOriginalCadence()
	{
		bool previous = LiquidMorphController.AnimationsEnabled;
		try
		{
			LiquidMorphController.AnimationsEnabled = true;
			var clock = new ScanClock();
			using (var preview = new PhonePreview(clock))
			{
				var initial = preview.Snapshot;
				var top = preview.Frame();
				Assert.True(clock.Running);
				clock.Milliseconds = 1300;
				var bottom = preview.Frame();
				Assert.False(top.SequenceEqual(bottom));
				clock.Milliseconds = 2600;
				Assert.True(top.SequenceEqual(preview.Frame()));
				Assert.Equal(1, clock.Starts);
				foreach (var state in new[] { initial.State with { Downloads = 1 }, initial.State with { Uploads = 1 }, PhoneShareState.Empty })
				{
					preview.Snapshot = initial with { State = state };
					var still = preview.Frame();
					Assert.False(clock.Running);
					clock.Milliseconds += 650;
					Assert.True(still.SequenceEqual(preview.Frame()));
					preview.Snapshot = initial;
					preview.Draw();
					Assert.True(clock.Running);
				}
				LiquidMorphController.AnimationsEnabled = false;
				preview.Draw();
				Assert.False(clock.Running);
				LiquidMorphController.AnimationsEnabled = true;
				preview.Draw();
				Assert.True(clock.Running);
			}
			Assert.False(clock.Running);
		}
		finally { LiquidMorphController.AnimationsEnabled = previous; }
	}

	private sealed class ScanClock : TimeProvider, ITimer
	{
		public long Milliseconds;
		public int Starts;
		public bool Running;
		public override long TimestampFrequency => 1000;
		public override long GetTimestamp() => Milliseconds;
		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			Assert.False(Running);
			Assert.Equal(TimeSpan.FromMilliseconds(33), dueTime);
			Assert.Equal(dueTime, period);
			Running = true;
			Starts++;
			return this;
		}
		public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
		public void Dispose() => Running = false;
		public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
	}

	private sealed class PhonePreview : IDisposable
	{
		public PhoneViewSnapshot Snapshot = new(PhoneShareServer.CreateDemoState(),
			[new ShelfItem("example.pdf", "会议资料 — sample.pdf", ".pdf", false)]);
		public readonly PhoneDrawerWidget Drawer;
		public readonly SKBitmap Bitmap = new(300, 500);
		private readonly SKCanvas _canvas;
		private readonly Action<SKCanvas> _draw;
		private readonly GlimbarDrawerWindow _window = new();

		public PhonePreview(ScanClock? clock = null)
		{
			// Supply only client metrics. Never create a native window or start a capture/server.
			Drawer = new PhoneDrawerWidget(() => Snapshot, () => { }, () => { }, 300, clock ?? new ScanClock());
			typeof(GlimbarDrawerWindow).GetProperty("Width")!.SetValue(_window, Bitmap.Width);
			typeof(GlimbarDrawerWindow).GetProperty("Height")!.SetValue(_window, Bitmap.Height);
			typeof(DesktopWidgetWindow).GetProperty("DrawerWindow", Instance)!.SetValue(Drawer, _window);
			_canvas = new SKCanvas(Bitmap);
			_draw = typeof(PhoneDrawerWidget).GetMethod("Draw", Instance)!.CreateDelegate<Action<SKCanvas>>(Drawer);
			typeof(PhoneDrawerWidget).GetMethod("OnOpened", Instance)!.Invoke(Drawer, null);
		}

		public void Draw() => _draw(_canvas);
		public byte[] Frame() { Draw(); return Bitmap.Bytes; }

		public void Dispose()
		{
			typeof(PhoneDrawerWidget).GetMethod("OnClosed", Instance)!.Invoke(Drawer, null);
			_window.Dispose();
			_canvas.Dispose();
			Bitmap.Dispose();
		}
	}

	private const string Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
	private delegate void Update(string id, string? name, IReadOnlyDictionary<string, object> properties, bool added, bool lowEnergy);

	[Fact]
	public void RepeatedMusicClockReports()
	{
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(4), DateTimeOffset.UnixEpoch, true);
		var previous = new MediaSnapshot(true, true, "Track", "Artist", "Player", timeline, true, true, false, 1);
		var report = new MediaSession.MediaClock(true, timeline, true, true, false);
		int replacements = 0;
		Measure("repeated music clock", 100_000, () =>
		{
			var next = MediaSession.ApplyClock(previous, report);
			if (!ReferenceEquals(previous, next)) replacements++;
			previous = next;
		});
		output.WriteLine($"clock replacements with warmup: {replacements}");
		Assert.Equal(timeline, previous.Timeline);
		var lyrics = new LyricsService.LyricsResult("track", null, true);
		Func<LyricsView> getView = () => new LyricsView(previous, lyrics, true, true);
		LyricsView? last = getView();
		int matches = 0;
		Measure("unchanged lyrics checks", 100_000, () => { if (last == getView()) matches++; });
		Assert.Equal(500_010, matches);
	}

	[Fact]
	public void RapidTrackChanges()
	{
		using var media = new MediaSession();
		var schedule = typeof(MediaSession).GetMethod("ScheduleRetries", Instance)!.CreateDelegate<Action>(media);
		schedule();
		long timers = Timer.ActiveCount;
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 100; i++) schedule();
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		output.WriteLine($"100 track changes after warmup: {Timer.ActiveCount - timers} additional timers, {bytes} bytes");
	}

	[Fact]
	public void DeviceSnapshotsStayReadOnlyAndChangesAreVisibleBeforeNotifications()
	{
		using var service = new BluetoothDeviceService();
		var update = typeof(BluetoothDeviceService).GetMethod("UpdateDevice", Instance)!.CreateDelegate<Update>(service);
		var remove = typeof(BluetoothDeviceService).GetMethod("RemoveDevice", Instance)!.CreateDelegate<Action<string>>(service);
		var properties = new Dictionary<string, object> { [Battery] = (byte)87 };
		var changes = new List<BluetoothEvent>();
		service.DeviceChanged += (change, device) =>
		{
			changes.Add(change);
			if (change == BluetoothEvent.Disconnected) Assert.DoesNotContain(device, service.GetConnectedDevices());
			else Assert.Contains(device, service.GetConnectedDevices());
		};
		Assert.Empty(service.GetConnectedDevices());
		update("a", "Keys", properties, true, false);
		var original = service.GetConnectedDevices();
		Assert.Throws<NotSupportedException>(() => ((IList<BluetoothDeviceInfo>)original)[0] = default);
		update("a", null, properties, false, false);
		Assert.Same(original, service.GetConnectedDevices());
		update("a", "Keys II", properties, false, false);
		Assert.Equal("Keys II", Assert.Single(service.GetConnectedDevices()).Name);
		properties[Battery] = (byte)80;
		update("a", null, properties, false, false);
		Assert.Equal(80, Assert.Single(service.GetConnectedDevices()).BatteryPercent);
		Assert.Equal(87, Assert.Single(original).BatteryPercent);
		Assert.Equal("Keys", original[0].Name);
		update("b", "Speaker", properties, true, false);
		Assert.Equal(["a", "b"], service.GetConnectedDevices().Select(d => d.Id));
		remove("a");
		Assert.Equal("b", Assert.Single(service.GetConnectedDevices()).Id);
		typeof(BluetoothDeviceService).GetField("_watcherStartCount", Instance)!.SetValue(service, 1);
		remove("b");
		Assert.Empty(service.GetConnectedDevices());
		Assert.Equal([BluetoothEvent.Connected, BluetoothEvent.BatteryChanged, BluetoothEvent.Connected, BluetoothEvent.Disconnected], changes);
	}

	[Fact]
	public void ConnectedDevicesReads()
	{
		using var service = new BluetoothDeviceService();
		var update = typeof(BluetoothDeviceService).GetMethod("UpdateDevice", Instance)!.CreateDelegate<Update>(service);
		var properties = new Dictionary<string, object> { [Battery] = (byte)66, ["System.Devices.Aep.IsPaired"] = true };
		for (int i = 0; i < 4; i++) update($"d{i}", $"Device {i}", properties, true, false);
		int changes = 0;
		service.DeviceChanged += (_, _) => changes++;
		int count = 0;
		Assert.Equal(0, Measure("4 devices", 100_000, () => count += service.GetConnectedDevices().Count));
		Assert.Equal((10 + 5 * 100_000) * 4, count);
		int tick = 0;
		Measure("4 devices with a battery change every 1000 reads", 100_000, () =>
		{
			if (++tick % 1000 == 0)
			{
				properties[Battery] = (byte)(66 + tick / 1000 % 2);
				update("d0", null, properties, false, false);
			}
			count += service.GetConnectedDevices().Count;
		});
		Assert.Equal(66, service.GetConnectedDevices()[0].BatteryPercent);
		Assert.Equal(500, changes);
	}
}
