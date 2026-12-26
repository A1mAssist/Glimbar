using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Glimbar.Platform.Graphics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Widgets;

namespace Glimbar.Platform.Windows;

internal sealed class ShelfService : IDisposable
{
	public const int Capacity = 12;

	private volatile ShelfItem[] _items = Array.Empty<ShelfItem>();

	private ShelfFileDragDrop? _dropTarget;

	public bool IsDragOver { get; private set; }

	public bool IsDropEnabled { get; set; } = true;

	public event Action? ItemsChanged;

	public event Action<IReadOnlyList<ShelfItem>>? ItemsAdded;

	public event Action<int>? ItemsSkipped;

	public event Action<bool>? DragOverChanged;

	public IReadOnlyList<ShelfItem> Items => _items;

	public string[] PinnedPaths() => _items.Where(item => item.IsPinned).Select(item => item.Path).ToArray();

	public void RestorePins(IReadOnlyList<string> paths)
	{
		if (paths.Count == 0) return;
		// Resolve availability on the worker when the shelf opens, not during startup.
		var pins = paths.Select(path => CreateItem(path, false) with { IsPinned = true }).ToArray();
		_items = [.. pins, .. _items.Where(item => !paths.Contains(item.Path, StringComparer.OrdinalIgnoreCase))
			.Take(Capacity - pins.Length)];
		ItemsChanged?.Invoke();
	}

	public void TogglePin(int index)
	{
		var items = _items;
		if ((uint)index >= (uint)items.Length) return;
		var updated = (ShelfItem[])items.Clone();
		updated[index] = items[index] with { IsPinned = !items[index].IsPinned };
		_items = updated;
		ItemsChanged?.Invoke();
	}

	private static ShelfItem CreateItem(string path, bool directory)
	{
		string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
		if (name.Length == 0) name = path;
		return new ShelfItem(path, name, directory ? "" : Path.GetExtension(name).TrimStart('.').ToUpperInvariant(), directory);
	}

	internal static ShelfItem CheckOriginal(ShelfItem item)
	{
		bool directory = Directory.Exists(item.Path);
		bool missing = !directory && !File.Exists(item.Path);
		if (missing || directory == item.IsDirectory)
			return missing == item.IsMissing ? item : item with { IsMissing = missing };
		return CreateItem(item.Path, directory) with { IsPinned = item.IsPinned };
	}

	public void UpdateAvailability(IReadOnlyList<ShelfItem> original, ShelfItem[] checkedItems)
	{
		if (!ReferenceEquals(_items, original) || original.SequenceEqual(checkedItems)) return;
		_items = checkedItems;
		ItemsChanged?.Invoke();
	}

	public void AttachDropTarget(nint windowHandle)
	{
		_dropTarget = new ShelfFileDragDrop(windowHandle);
		_dropTarget.DragOverChanged += (bool isOver) =>
		{
			if (IsDropEnabled)
			{
				IsDragOver = isOver;
				DragOverChanged?.Invoke(isOver);
			}
		};
		_dropTarget.FilesDropped += (IReadOnlyList<string> droppedPaths) =>
		{
			if (IsDropEnabled)
			{
				AddPaths(droppedPaths);
			}
		};
	}

	public void AddPaths(IReadOnlyList<string> paths)
	{
		List<ShelfItem> addedItems = new List<ShelfItem>();
		foreach (string item in paths)
		{
			if (!string.IsNullOrWhiteSpace(item))
			{
				bool isDirectory = Directory.Exists(item);
				if (isDirectory || File.Exists(item))
				{
					addedItems.Add(CreateItem(item, isDirectory));
				}
			}
		}
		var pins = _items.Where(item => item.IsPinned).ToArray();
		var others = _items.Where(item => !item.IsPinned).ToArray();
		addedItems.RemoveAll(added =>
		{
			int index = Array.FindIndex(pins, pin => string.Equals(pin.Path, added.Path, StringComparison.OrdinalIgnoreCase));
			if (index < 0) return false;
			if (pins[index].IsMissing) pins[index] = added with { IsPinned = true };
			return true;
		});
		var merged = ListMergeResult.Merge(others, addedItems, item => item.Path, Capacity - pins.Length);
		_items = [.. pins, .. merged.Items];
		ItemsChanged?.Invoke();
		if (merged.Added.Count > 0)
		{
			ItemsAdded?.Invoke(merged.Added);
		}
		if (merged.Overflow > 0)
		{
			ItemsSkipped?.Invoke(merged.Overflow);
		}
	}

	public void RemoveAt(int index)
	{
		ShelfItem[] items = _items;
		if (index >= 0 && index < items.Length)
		{
			_items = [.. items.AsSpan(0, index), .. items.AsSpan(index + 1)];
			ItemsChanged?.Invoke();
		}
	}

	public void Clear()
	{
		if (_items.Any(item => !item.IsPinned))
		{
			_items = _items.Where(item => item.IsPinned).ToArray();
			ItemsChanged?.Invoke();
		}
	}

	public void RemovePaths(IReadOnlySet<string> paths)
	{
		ShelfItem[] items = _items;
		ShelfItem[] remainingItems = items.Where((ShelfItem shelfItem) => !paths.Contains(shelfItem.Path)).ToArray();
		if (remainingItems.Length != items.Length)
		{
			_items = remainingItems;
			ItemsChanged?.Invoke();
		}
	}

	public static void StartDrag(IReadOnlyList<string> paths)
	{
		if (paths.Count != 0)
		{
			ShelfFileDragDrop.StartDrag(paths);
		}
	}

	public static void OpenItem(string path)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Shelf open failed: " + exception.Message);
		}
	}

	public void Dispose()
	{
		_dropTarget?.Dispose();
	}
}
