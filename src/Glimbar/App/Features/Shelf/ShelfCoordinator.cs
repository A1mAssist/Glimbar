using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Shelf;

internal sealed class ShelfCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _windows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly NotificationCoordinator _notifications;
	private readonly ShareSheetService _shareSheet;
	private readonly Func<string, SKImage?> _thumbnailProvider;
	// Built after this coordinator; shelf events only arrive once the runtime is wired.
	private RedrawRequest _redraw = null!;
	private FrameLoopCoordinator _frameLoop = null!;
	private DisplayCoordinator _display = null!;
	private PhoneShareCoordinator _phoneShare = null!;

	private readonly ShelfService _service = new();
	private readonly ShelfThumbnailCache _thumbnails = new();
	private readonly HashSet<string> _pathsBeingAdded = new(StringComparer.OrdinalIgnoreCase);
	private readonly System.Collections.Concurrent.ConcurrentQueue<string> _incomingPhoneFiles = new();
	private readonly System.Collections.Concurrent.ConcurrentQueue<string> _droppedFiles = new();
	private volatile ShelfItem[] _itemsSnapshot = Array.Empty<ShelfItem>();
	private IReadOnlyList<ShelfItem> _renderedItems = Array.Empty<ShelfItem>();
	private float _scroll;
	private volatile ShelfSelection _selection = ShelfSelection.Empty;
	private bool _shelfVisible;
	private bool _rememberPins;
	private IReadOnlyList<string> _savedPins = [];

	internal ShelfCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> windows,
		Stopwatch uptimeStopwatch,
		NotificationCoordinator notifications,
		ShareSheetService shareSheet)
	{
		_settingsStore = settingsStore;
		_windows = windows;
		_uptimeStopwatch = uptimeStopwatch;
		_notifications = notifications;
		_shareSheet = shareSheet;
		_thumbnailProvider = _thumbnails.GetOrRequest;
	}

	internal void AttachCollaborators(FrameLoopCoordinator frameLoop, DisplayCoordinator display, PhoneShareCoordinator phoneShare)
	{
		_frameLoop = frameLoop;
		_redraw = frameLoop.Redraw;
		_display = display;
		_phoneShare = phoneShare;
	}

	internal IReadOnlyList<ShelfItem> ItemsSnapshot => _itemsSnapshot;

	internal IReadOnlyList<ShelfItem> RenderedItems => _renderedItems;

	internal ShelfSelection Selection => _selection;

	internal bool IsDragOver => _service.IsDragOver;

	internal float PanelScroll => Math.Clamp(_scroll, 0f, Math.Max(0, _renderedItems.Count - 1));

	internal int RowCount => (_service.Items.Count + 3) / 4;

	internal Func<string, SKImage?> ThumbnailProvider => _thumbnailProvider;

	internal void AttachWindow(IslandWindow window)
	{
		_service.AttachDropTarget(window.Overlay.Handle);
		_service.ItemsChanged += _display.InvalidateIsland;
		_service.ItemsChanged += () =>
		{
			_selection = _selection.Retain(GetShelfPaths());
		};
		_service.DragOverChanged += HandleShelfChanged;
		_service.ItemsAdded += HandleShelfItemsAdded;
	}

	internal void WireBackgroundServices()
	{
		_service.ItemsAdded += HandleMediaShelfItem;
		_service.ItemsSkipped += (int itemCount) =>
		{
			_notifications.Show(GlimbarLocalization.TranslateFormat("The shelf holds {0} files", 12), (itemCount == 1) ? GlimbarLocalization.Translate("1 file was left out.") : GlimbarLocalization.TranslateFormat("{0} files were left out.", itemCount), null, 0f, NoticeGlyph.Warning);
		};
		_thumbnails.ThumbnailReady += () =>
		{
			_redraw.Request();
			_display.InvalidateIsland();
		};
		_service.ItemsChanged += () =>
		{
			_itemsSnapshot = _service.Items.Where(item => !item.IsMissing).ToArray();
			SavePinsIfChanged();
		};
		var settings = _settingsStore.Current;
		if (settings.RememberPinnedShelfItems)
		{
			_rememberPins = true;
			_savedPins = settings.PinnedShelfPaths;
			_service.RestorePins(_savedPins);
		}
	}

	internal void ApplySettings(AppSettings settings)
	{
		_service.IsDropEnabled = settings.ShelfEnabled;
		if (_rememberPins == settings.RememberPinnedShelfItems) return;
		_rememberPins = settings.RememberPinnedShelfItems;
		_savedPins = settings.PinnedShelfPaths;
		SavePinsIfChanged();
	}

	private void SavePinsIfChanged()
	{
		if (!_rememberPins) return;
		var paths = _service.PinnedPaths();
		if (_savedPins.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase)) return;
		_savedPins = paths;
		_settingsStore.QueueEdit(settings => settings.RememberPinnedShelfItems
			? settings with { PinnedShelfPaths = paths } : settings);
	}

	internal void ReleaseRetiredImages() => _thumbnails.DisposeRetiredImages();

	internal IReadOnlyList<ShelfItem> SyncRenderedItems()
	{
		var shelfItems = _service.Items;
		if (!ReferenceEquals(shelfItems, _renderedItems))
			_renderedItems = shelfItems;
		return _renderedItems;
	}

	internal void RefreshSelectionVisibility()
	{
		if (!_selection.Active && _service.Items.Count == 0)
		{
			_shelfVisible = false;
			return;
		}
		bool shelfPanelStillActive = false;
		for (int i = 0; i < _windows.Count; i++)
		{
			var window = _windows[i];
			if (window.PanelController.CurrentPanel == CardPanel.Shelf
				&& (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsAnimating))
			{
				shelfPanelStillActive = true;
				break;
			}
		}
		if (shelfPanelStillActive && !_shelfVisible) CheckOriginals();
		_shelfVisible = shelfPanelStillActive;
		if (!shelfPanelStillActive && _selection.Active)
			_selection = ShelfSelection.Empty;
	}

	// A disconnected drive can stall a metadata lookup. Never probe it on the input thread.
	private void CheckOriginals(IReadOnlyList<string>? paths = null, Action? ready = null)
	{
		var items = _service.Items;
		_ = Task.Run(() =>
		{
			var checkedItems = items.Select(item => paths == null || paths.Contains(item.Path, StringComparer.OrdinalIgnoreCase)
				? ShelfService.CheckOriginal(item) : item).ToArray();
			_frameLoop.Post(() =>
			{
				_service.UpdateAvailability(items, checkedItems);
				if (paths == null || ready == null) return;
				if (paths.All(path => _service.Items.Any(item => item.Path == path)) && OriginalsAvailable(checkedItems, paths))
					ready();
			});
		});
	}

	private bool OriginalsAvailable(IReadOnlyList<ShelfItem> items, IReadOnlyList<string> paths)
	{
		var missing = items.FirstOrDefault(item => item.IsMissing && paths.Contains(item.Path, StringComparer.OrdinalIgnoreCase));
		if (missing == null) return true;
		_notifications.Show(GlimbarLocalization.Translate("Original unavailable"), missing.Name, null, 0f, NoticeGlyph.Warning);
		return false;
	}

	internal void StartItemDrag(int visibleIndex)
	{
		int index = MapShelfIndex(visibleIndex);
		if (index < 0) return;
		var paths = _selection.VisiblePaths(GetShelfPaths(), _service.Items[index].Path);
		if (OriginalsAvailable(_service.Items, paths)) ShelfService.StartDrag(paths);
	}

	internal bool Scroll(IslandWindow window, float delta)
	{
		if (_service.Items.Count > window.Renderer.VisibleShelfSlots)
		{
			_scroll = Math.Clamp(_scroll + delta, 0f, _service.Items.Count - window.Renderer.VisibleShelfSlots);
			return true;
		}
		return false;
	}

	internal void EnqueuePhoneFile(string path) => _incomingPhoneFiles.Enqueue(path);

	internal void EnqueueDroppedFile(string path) => _droppedFiles.Enqueue(path);

	internal void AddPathsBeingAdded(IEnumerable<string> paths) => _pathsBeingAdded.UnionWith(paths);

	internal void RemovePathsBeingAdded(IEnumerable<string> paths) => _pathsBeingAdded.ExceptWith(paths);

	internal void AddPaths(IReadOnlyList<string> paths) => _service.AddPaths(paths);

	internal void AddIncomingFile(string path)
	{
		bool added = _pathsBeingAdded.Add(path);
		try
		{
			_service.AddPaths([path]);
		}
		finally
		{
			if (added) _pathsBeingAdded.Remove(path);
		}
	}

	internal void DrainPhoneFiles()
	{
		while (_incomingPhoneFiles.TryDequeue(out var path))
		{
			AddIncomingFile(path);
			_notifications.Show(GlimbarLocalization.Translate("From your phone"),
				GlimbarLocalization.TranslateFormat("{0} is on the shelf", Path.GetFileName(path)), null, 0f, NoticeGlyph.Phone);
		}
	}

	internal void DrainDroppedFiles()
	{
		while (_droppedFiles.TryDequeue(out var droppedPath))
		{
			AddIncomingFile(droppedPath);
			if (!MediaFileClassifier.IsMediaFile(droppedPath) || !_settingsStore.Current.MediaInfoOnDrop)
				_notifications.Show(GlimbarLocalization.Translate("On the shelf"), Path.GetFileName(droppedPath), null, 0f, NoticeGlyph.Files);
		}
	}

	internal void HandleClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ShelfItem:
			case IslandHit.ShelfPin:
			case IslandHit.ShelfRemove:
				int index = MapShelfIndex(hit.Index);
				if (index < 0)
					return;
				if (hit.Kind == IslandHit.ShelfItem)
					SelectShelfItem(index);
				else if (hit.Kind == IslandHit.ShelfPin)
					_service.TogglePin(index);
				else
					_service.RemoveAt(index);
				break;
			case IslandHit.ShelfClear:
				if (_selection.Active)
					_service.RemovePaths(_selection.Paths);
				else
					_service.Clear();
				break;
			case IslandHit.ShelfSelect:
				_selection = _selection.Active ? _selection.Clear() : _selection.Activate();
				break;
			case IslandHit.ShelfSelectAll:
				string[] paths = GetShelfPaths();
				_selection = _selection.ContainsAll(paths) ? _selection.ClearPaths() : _selection.WithPaths(paths);
				break;
			case IslandHit.ShelfShare:
				var shared = _selection.Active
					? GetShelfPaths().Where(_selection.Contains).ToArray()
					: GetShelfPaths();
				CheckOriginals(shared, () => _shareSheet.ShowShareSheet(shared));
				break;
			case IslandHit.ShelfToPhone:
			case IslandHit.ShelfFromPhone:
				_phoneShare.Open(window, hit.Kind == IslandHit.ShelfFromPhone, _uptimeStopwatch.Elapsed.TotalSeconds);
				break;
		}
	}

	internal bool HandleItemClick(IslandWindow window)
	{
		if (window.PanelController.Mode != IslandMode.Expanded || window.PanelController.CurrentPanel != CardPanel.Shelf)
		{
			return false;
		}
		Hit hit = window.GetPointerHit();
		if (hit.Kind == IslandHit.ShelfItem)
		{
			int shelfIndex = MapShelfIndex(hit.Index);
			if (shelfIndex >= 0)
			{
				IReadOnlyList<string> selectedPaths = _selection.VisiblePaths(GetShelfPaths(), _service.Items[shelfIndex].Path);
				CheckOriginals(selectedPaths, () =>
				{
					try
					{
						StringCollection stringCollection = new StringCollection();
						foreach (string item in selectedPaths)
						{
							stringCollection.Add(item);
						}
						DataObject dataObject = new DataObject();
						dataObject.SetFileDropList(stringCollection);
						System.Windows.Clipboard.SetDataObject(dataObject, copy: true);
						string notificationLabel = selectedPaths.Count == 1
							? Path.GetFileName(selectedPaths[0])
							: $"{GlimbarLocalization.Translate("Files")}: {selectedPaths.Count}";
						_frameLoop.Post(() =>
						{
							_notifications.Show(GlimbarLocalization.Translate("Copied"), notificationLabel, null, 0f, NoticeGlyph.Files);
						});
					}
					catch (Exception exception) when (exception is ExternalException or IOException)
					{
						AppLogger.Log("Copy shelf files: " + exception.Message);
						_frameLoop.Post(() =>
						{
							_notifications.Show(GlimbarLocalization.Translate("Could not copy"), exception.Message, null, 0f, NoticeGlyph.Warning);
						});
					}
				});
				return true;
			}
		}
		return false;
	}

	private void HandleShelfItemsAdded(IReadOnlyList<ShelfItem> update)
	{
		if (update.Count != 0 && _pathsBeingAdded.Count <= 0)
		{
			OpenShelfPanel(_windows[0]);
			_display.InvalidateIsland();
		}
	}

	private void HandleShelfChanged(bool changed)
	{
		if (changed)
		{
			OpenShelfPanel(_windows[0]);
		}
		_display.InvalidateIsland();
	}

	private static int FindReferenceIndex<TItem>(IReadOnlyList<TItem> previous, int index, IReadOnlyList<TItem> current) where TItem : class
	{
		if (index < 0 || index >= previous.Count)
		{
			return -1;
		}
		TItem previousItem = previous[index];
		for (int currentIndex = 0; currentIndex < current.Count; currentIndex++)
		{
			if (current[currentIndex] == previousItem)
			{
				return currentIndex;
			}
		}
		return -1;
	}

	private int MapShelfIndex(int index)
	{
		return FindReferenceIndex(_renderedItems, index, _service.Items);
	}

	private string[] GetShelfPaths()
	{
		return _service.Items.Select((ShelfItem shelfItem) => shelfItem.Path).ToArray();
	}

	private void SelectShelfItem(int index)
	{
		bool ctrlPressed = (Win32NativeApi.GetKeyState(17) & 0x8000) != 0;
		if (_selection.Active | ctrlPressed)
		{
			_selection = _selection.Toggle(_service.Items[index].Path);
		}
		else
		{
			string path = _service.Items[index].Path;
			CheckOriginals([path], () => ShelfService.OpenItem(path));
		}
	}

	private void HandleMediaShelfItem(IReadOnlyList<ShelfItem> items)
	{
		if (!_settingsStore.Current.MediaInfoOnDrop || items.Count > 1)
		{
			return;
		}
		ShelfItem? mediaItem = items.FirstOrDefault((ShelfItem shelfItem) => !shelfItem.IsDirectory && MediaFileClassifier.IsMediaFile(shelfItem.Path) && !_pathsBeingAdded.Contains(shelfItem.Path));
		if (mediaItem is null)
		{
			return;
		}
		Task.Run(async () =>
		{
			string text = await MediaFileClassifier.DescribeMediaFile(mediaItem.Path);
			if (text.Length > 0)
			{
				_notifications.Show(mediaItem.Name, text, null, 0f, NoticeGlyph.Media);
			}
		});
	}

	private void OpenShelfPanel(IslandWindow window)
	{
		window.PanelController.SelectPanel(CardPanel.Shelf);
		window.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "the shelf");
	}

	public void Dispose()
	{
		_service.Dispose();
		_thumbnails.Dispose();
	}
}
