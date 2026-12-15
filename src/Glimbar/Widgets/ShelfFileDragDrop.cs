using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Glimbar.App;
using Glimbar.Windowing;
using OleDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Glimbar.Widgets;

internal sealed class ShelfFileDragDrop : IDropTarget, IDisposable
{
	private const int DropAccepted = 0x40100;
	private const int DropCanceled = 0x40101;
	private const int UseDefaultCursors = 0x40102;

	internal sealed class ShelfDropSource : IDropSource
	{
		public int QueryContinueDrag(bool escapePressed, uint keyState)
		{
			if (escapePressed)
			{
				return DropCanceled;
			}
			return (keyState & (uint)DragDropKeyStates.LeftMouseButton) != 0 ? 0 : DropAccepted;
		}

		public int GiveFeedback(uint effect) => UseDefaultCursors;
	}

	private readonly OleDropRegistration _registration;
	private bool _hasFiles;

	public event Action<bool>? DragOverChanged;
	public event Action<IReadOnlyList<string>>? FilesDropped;

	public ShelfFileDragDrop(nint windowHandle)
	{
		_registration = new OleDropRegistration(windowHandle, this);
	}

	private static uint DropEffect(bool hasFiles) => hasFiles ? (uint)DragDropEffects.Copy : 0;

	int IDropTarget.DragEnter(OleDataObject data, uint keyState, NativePoint point, ref uint effect)
	{
		_hasFiles = ReadFilePaths(data).Count > 0;
		effect = DropEffect(_hasFiles);
		if (_hasFiles)
		{
			DragOverChanged?.Invoke(true);
		}
		return 0;
	}

	int IDropTarget.DragOver(uint keyState, NativePoint point, ref uint effect)
	{
		effect = DropEffect(_hasFiles);
		return 0;
	}

	int IDropTarget.DragLeave()
	{
		if (_hasFiles)
		{
			DragOverChanged?.Invoke(false);
		}
		_hasFiles = false;
		return 0;
	}

	int IDropTarget.Drop(OleDataObject data, uint keyState, NativePoint point, ref uint effect)
	{
		var paths = ReadFilePaths(data);
		AppLogger.Log($"Drop: {paths.Count} path(s)");
		effect = DropEffect(paths.Count > 0);
		_hasFiles = false;
		DragOverChanged?.Invoke(false);
		if (paths.Count > 0)
		{
			FilesDropped?.Invoke(paths);
		}
		return 0;
	}

	private static IReadOnlyList<string> ReadFilePaths(OleDataObject data)
	{
		try
		{
			var payload = new DataObject(data);
			if (payload.GetDataPresent(DataFormats.FileDrop) && payload.GetData(DataFormats.FileDrop) is string[] files)
			{
				return files.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Drop data unreadable: " + exception.Message);
		}
		return [];
	}

	public static bool StartDrag(IReadOnlyList<string> paths)
	{
		if (paths.Count == 0)
		{
			return false;
		}
		try
		{
			const uint allowedEffects = (uint)(DragDropEffects.Copy | DragDropEffects.Link);
			var payload = new DataObject(DataFormats.FileDrop, paths.ToArray());
			int result = Win32NativeApi.DoDragDrop(payload, new ShelfDropSource(), allowedEffects, out uint effect);
			return result == DropAccepted && effect != 0;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Drag out failed: " + exception.Message);
			return false;
		}
	}

	public void Dispose() => _registration.Dispose();
}
