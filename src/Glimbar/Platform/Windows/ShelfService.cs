using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Glimbar.App;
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
					string fileName = Path.GetFileName(item.TrimEnd(new char[2] { '\\', '/' }));
					string extension = (isDirectory ? "" : Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant());
					addedItems.Add(new ShelfItem(item, fileName, extension, isDirectory));
				}
			}
		}
		var merged = ListMergeResult.Merge<ShelfItem>(_items, addedItems, item => item.Path, Capacity);
		_items = merged.Items.ToArray();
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
		if (_items.Length != 0)
		{
			_items = Array.Empty<ShelfItem>();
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

	public void OpenItemAt(int index)
	{
		ShelfItem[] items = _items;
		if (index < 0 || index >= items.Length)
		{
			return;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(items[index].Path)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Shelf open failed: " + exception.Message);
		}
	}

	public void Dispose()
	{
		_dropTarget?.Dispose();
	}
}
