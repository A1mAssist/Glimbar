using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Glimbar.Windowing;
using Glimbar.Configuration;
using Glimbar.Core.Taskbar;
using SkiaSharp;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool HasOpenIconFlyout() => _openIconFlyoutCount > 0;

	private static IEnumerable<int> GetOverflowIndices(TaskbarOverlayController bar, TaskbarSlotKind kind, int count)
	{
		var occupied = new HashSet<int>();
		for (int index = 0; index < bar.GetSlotCount(); index++)
		{
			var slot = bar.GetSlot(index);
			if (slot.Kind == kind) occupied.Add(slot.Index);
		}
		for (int index = 0; index < count; index++)
			if (!occupied.Contains(index)) yield return index;
	}

	private void ShowTrayIconFlyout(TaskbarScene scene, TaskbarPress press)
	{
		if (ActiveTaskbarOverlay is not { } bar) return;
		var sources = BuildTrayFlyoutSources(bar, scene);
		ShowIconFlyout(bar, press, IconFlyoutKind.TrayIcons, sources, 16f, click =>
		{
			var button = click.RightButton ? MouseButton.Right : MouseButton.Left;
			var cell = click.Cell;
			if (click.Down)
			{
				if (click.RightButton)
					WindowServices.Popups.ArmTrayIconMenuGuard(FindTrayIconProcessId(GetTaskbarScene(bar), scene, click.Key));
				else
					WindowServices.Popups.DisarmTrayIconMenuGuard();
			}
			_taskbarShellHost?.DispatchTrayMouseButton(click.Key, button, click.Down, new SKRectI(cell.Left, cell.Top, cell.Right, cell.Bottom));
		});
	}

	internal static int FindTrayIconProcessId(TaskbarScene? current, TaskbarScene? opened, string iconId)
	{
		foreach (TaskbarScene? scene in new[] { current, opened })
		{
			if (scene == null) continue;
			foreach (var icon in scene.Tray)
				if (string.Equals(icon.Id, iconId, StringComparison.Ordinal))
					return icon.ProcessId;
		}
		return 0;
	}

	private void ShowAppIconFlyout(TaskbarScene scene, TaskbarPress press)
	{
		if (ActiveTaskbarOverlay is not { } bar) return;
		var owner = GetTaskbarWindowHandle();
		ShowIconFlyout(bar, press, IconFlyoutKind.Apps, BuildAppFlyoutSources(bar, scene), 24f, click =>
		{
			if (click.Down || GetTaskbarScene(bar) is not { } current) return;
			int index = IndexOfTaskbarApp(current, click.Key);
			if (index < 0) return;

			var app = current.Apps[index];
			if (click.RightButton)
			{
				UiDispatcher.Post(WindowServices.Popups.CloseIconFlyout);
				ShowTaskbarAppMenu(app);
			}
			else if (!TryActivateHiddenTaskbarApp(app))
			{
				ExecuteTaskbarAppAction(app, click.Front, owner, "click in the apps pop-up");
			}
		});
	}

	private List<FlyoutSource> BuildTrayFlyoutSources(TaskbarOverlayController bar, TaskbarScene scene) =>
		GetOverflowIndices(bar, TaskbarSlotKind.Tray, scene.Tray.Count)
			.Select(index => scene.Tray[index])
			.Select(icon => new FlyoutSource(icon.Id, icon.Title, icon.Icon, false))
			.ToList();

	private List<FlyoutSource> BuildAppFlyoutSources(TaskbarOverlayController bar, TaskbarScene scene) =>
		GetOverflowIndices(bar, TaskbarSlotKind.App, scene.Apps.Count)
			.Select(index => scene.Apps[index])
			.Select(app => new FlyoutSource(app.AppKey, GetTaskbarAppDisplayName(app), scene.AppIcons.GetValueOrDefault(app.AppKey), app.IsRunning))
			.ToList();

	private static List<FlyoutIcon> BuildFlyoutIcons(TaskbarOverlayController bar, IconFlyoutKind kind, IReadOnlyList<FlyoutSource> sources)
	{
		int traySize = (int)MathF.Round(16f * bar.DpiScale);
		return sources.Select(source => CreateFlyoutIcon(source, kind, traySize)).ToList();
	}

	internal static FlyoutIcon CreateFlyoutIcon(FlyoutSource source, IconFlyoutKind kind, int traySize)
	{
		if (source.Image is not { } image)
			return new FlyoutIcon(source.Key, source.Name, null, 0, false, source.Running);

		bool tray = kind == IconFlyoutKind.TrayIcons;
		var pixels = EncodeImageToBgraBytes(tray ? TaskbarOverlayRenderer.GetFittedTrayIcon(image, traySize) : image);
		int size = tray ? traySize : Math.Max(image.Width, image.Height);
		bool pale = tray && TaskbarOverlayRenderer.ShouldTintOnLightSurface(image);
		return new FlyoutIcon(source.Key, source.Name, pixels, size, pale, source.Running);
	}

	private void RefreshOpenIconFlyout()
	{
		if (!HasOpenIconFlyout() || _openIconFlyout is not { } flyout || !GetTaskbarOverlays().Contains(flyout.Bar))
			return;
		if (GetTaskbarScene(flyout.Bar) is not { } scene) return;

		var sources = flyout.Kind == IconFlyoutKind.TrayIcons
			? BuildTrayFlyoutSources(flyout.Bar, scene)
			: BuildAppFlyoutSources(flyout.Bar, scene);
		if (sources.SequenceEqual(flyout.Shown)) return;

		var icons = BuildFlyoutIcons(flyout.Bar, flyout.Kind, sources);
		_openIconFlyout = flyout with { Shown = sources };
		UiDispatcher.Post(() => WindowServices.Popups.UpdateIconFlyout(flyout.Kind, icons));
	}

	private void ShowIconFlyout(TaskbarOverlayController bar, TaskbarPress press, IconFlyoutKind kind,
		List<FlyoutSource> sources, float iconScale, Action<FlyoutPress> onPress)
	{
		var settings = _settings;
		var icons = BuildFlyoutIcons(bar, kind, sources);
		var strip = bar.StripScreenBounds;
		var slot = press.SlotOnScreen;
		var owner = bar.Window.Handle;
		var timing = OpenTiming.CaptureNow();
		ResetTaskbarHover((string?)null);
		_openIconFlyoutCount++;
		_openIconFlyout = new OpenFlyout(bar, kind, sources);
		foreach (var overlay in GetTaskbarOverlays()) overlay.NeedsRedraw = true;

		string label = kind == IconFlyoutKind.Apps ? "apps" : "tray icons";
		AppLogger.Log($"Taskbar: the {label} pop-up asked for with {icons.Count} icon(s)");
		UiDispatcher.Post(() => WindowServices.Popups.ShowIconFlyout(settings, kind, icons, iconScale,
			(strip.Left, strip.Top, strip.Right, strip.Bottom), (slot.Left, slot.Top, slot.Right, slot.Bottom),
			owner, timing, click => PostToMainThread(() => onPress(click)), () => PostToMainThread(OnIconFlyoutClosed),
			kind == IconFlyoutKind.TrayIcons ? drag => PostToMainThread(() => UpdateFlyoutTrayDrag(drag)) : null,
			kind == IconFlyoutKind.TrayIcons ? hover => PostToMainThread(() => RelayFlyoutTrayHover(hover)) : null));
	}

	private void OnIconFlyoutClosed()
	{
		_openIconFlyoutCount = Math.Max(0, _openIconFlyoutCount - 1);
		if (_openIconFlyoutCount == 0)
		{
			_openIconFlyout = null;
			ResetFlyoutTrayHover();
		}
		foreach (var overlay in GetTaskbarOverlays()) overlay.NeedsRedraw = true;
	}

	private static unsafe byte[]? EncodeImageToBgraBytes(SKImage image)
	{
		if (image.Width != image.Height)
		{
			int size = Math.Max(image.Width, image.Height);
			using SKSurface surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
			if (surface == null)
			{
				return null;
			}
			surface.Canvas.Clear(SKColors.Transparent);
			surface.Canvas.DrawImage(image, (size - image.Width) / 2f, (size - image.Height) / 2f,
				new SKSamplingOptions(SKFilterMode.Nearest));
			using SKImage square = surface.Snapshot();
			return EncodeImageToBgraBytes(square);
		}
		SKImageInfo dstInfo = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		byte[] pixels = new byte[dstInfo.BytesSize];
		fixed (byte* dstPixels = pixels)
		{
			if (!image.ReadPixels(dstInfo, (nint)dstPixels, dstInfo.RowBytes, 0, 0))
			{
				return null;
			}
			return pixels;
		}
	}
}
