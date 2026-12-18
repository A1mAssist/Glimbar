using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleShelfItemsAdded(IReadOnlyList<ShelfItem> update)
	{
		if (update.Count != 0 && _shelfPathsBeingAdded.Count <= 0)
		{
			OpenShelfPanel(IslandWindow);
			InvalidateIsland();
		}
	}

	private void HandleShelfChanged(bool changed)
	{
		if (changed)
		{
			OpenShelfPanel(IslandWindow);
		}
		InvalidateIsland();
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

	private int MapClipboardIndex(int index)
	{
		return FindReferenceIndex(_clipboardEntries, index, _clipboardHistoryStore.Entries);
	}

	private int MapShelfIndex(int index)
	{
		return FindReferenceIndex(_shelfItems, index, _shelfService.Items);
	}

	private string[] GetShelfPaths()
	{
		return _shelfService.Items.Select((ShelfItem shelfItem) => shelfItem.Path).ToArray();
	}

	private void SelectShelfItem(int index)
	{
		bool ctrlPressed = (Win32NativeApi.GetKeyState(17) & 0x8000) != 0;
		if (_shelfSelection.Active | ctrlPressed)
		{
			_shelfSelection = _shelfSelection.Toggle(_shelfService.Items[index].Path);
		}
		else
		{
			_shelfService.OpenItemAt(index);
		}
	}

	private bool HandleShelfItemClick(IslandWindow window)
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
				IReadOnlyList<string> selectedPaths = _shelfSelection.VisiblePaths(GetShelfPaths(), _shelfService.Items[shelfIndex].Path);
				UiDispatcher.Post(() =>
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
						Clipboard.SetDataObject(dataObject, copy: true);
						string notificationLabel = selectedPaths.Count == 1
							? Path.GetFileName(selectedPaths[0])
							: $"{GlimbarLocalization.Translate("Files")}: {selectedPaths.Count}";
						PostToMainThread(() =>
						{
							_notifications.Show(GlimbarLocalization.Translate("Copied"), notificationLabel, null, 0f, NoticeGlyph.Files);
						});
					}
					catch (Exception exception) when (exception is ExternalException or IOException)
					{
						AppLogger.Log("Copy shelf files: " + exception.Message);
						PostToMainThread(() =>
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

	private ClipboardEntry? GetClipboardEntry(int index)
	{
		if (index < 0 || index >= _clipboardEntries.Count)
		{
			return null;
		}
		return _clipboardEntries[index];
	}

	private void ToggleSnippet(string text)
	{
		UpdateSnippets((IReadOnlyList<Snippet> readOnlyList) =>
		{
			if (readOnlyList.Any((Snippet matchingSnippet) => matchingSnippet.Text == text))
			{
				return readOnlyList.Where((Snippet remainingSnippet) => remainingSnippet.Text != text).ToArray();
			}
			int writeIndex = 0;
			Snippet[] array = new Snippet[1 + readOnlyList.Count];
			foreach (Snippet readOnly in readOnlyList)
			{
				array[writeIndex] = readOnly;
				writeIndex++;
			}
			array[writeIndex] = new Snippet(ClipboardCaptureFilter.BuildSnippetLabel(text), text);
			return array;
		});
	}

	private void UpdateSnippets(Func<IReadOnlyList<Snippet>, IReadOnlyList<Snippet>> update)
	{
		_pendingSettingsUpdates.Enqueue((AppSettings appSettings) =>
		{
			IReadOnlyList<Snippet> readOnlyList = update(appSettings.Snippets);
			WindowServices.Settings.RefreshClipboardSnippets(readOnlyList);
			return appSettings with { Snippets = readOnlyList };
		});
		InvalidateIsland();
	}

	private void PickScreenColour()
	{
		ScreenColor? sampledColor = ScreenPixelSampler.GetColorAtCursor();
		if (!sampledColor.HasValue)
		{
			_notifications.Show(GlimbarLocalization.Translate("Colour"), GlimbarLocalization.Translate("That spot could not be read."), null, 0f, NoticeGlyph.Colour);
			return;
		}
		ScreenColor copiedColor = (_screenColour = sampledColor.GetValueOrDefault());
		_clipboardHistoryStore.TryCopyText(copiedColor.Hex);
		_hud.Show(HudKind.Color, _islandMetrics.HudSeconds + 1f, "");
	}

	private void HandleMediaShelfItem(IReadOnlyList<ShelfItem> items)
	{
		if (!_settings.MediaInfoOnDrop || items.Count > 1)
		{
			return;
		}
		ShelfItem? mediaItem = items.FirstOrDefault((ShelfItem shelfItem) => !shelfItem.IsDirectory && MediaFileClassifier.IsMediaFile(shelfItem.Path) && !_shelfPathsBeingAdded.Contains(shelfItem.Path));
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

	private IReadOnlyList<ClipboardEntry> GetVisibleClipboardEntries()
	{
		return _clipboardHistoryStore.Entries;
	}

	private void OpenShelfPanel(IslandWindow window)
	{
		window.PanelController.SelectPanel(CardPanel.Shelf);
		window.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "the shelf");
	}
}
