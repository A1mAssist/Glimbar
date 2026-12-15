using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using OleDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Glimbar.Widgets;

internal sealed class TaskbarFileDropTarget : IDropTarget, IDisposable
{
	private const string ShellIdListFormat = "Shell IDList Array";
	private readonly OleDropRegistration _registration;

	public bool IsDragOver { get; private set; }
	public IReadOnlyList<string> DraggedPaths { get; private set; } = [];
	public NativePoint DragPoint { get; private set; }
	public event Action<IReadOnlyList<string>>? FilesDropped;

	public TaskbarFileDropTarget(nint windowHandle)
	{
		_registration = new OleDropRegistration(windowHandle, this);
		if (_registration.IsRegistered && TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: drags over window 0x{windowHandle:X} are watched (thread {Environment.CurrentManagedThreadId}, {Thread.CurrentThread.GetApartmentState()})");
		}
	}

	private uint DropEffect => DraggedPaths.Count > 0 ? (uint)DragDropEffects.Link : 0;

	int IDropTarget.DragEnter(OleDataObject data, uint keyState, NativePoint point, ref uint effect)
	{
		IsDragOver = true;
		DragPoint = point;
		DraggedPaths = ReadDroppedPaths(data);
		effect = DropEffect;
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: a drag came over the bar at {point.X},{point.Y} ({DraggedPaths.Count} app(s) to pin)");
		}
		return 0;
	}

	int IDropTarget.DragOver(uint keyState, NativePoint point, ref uint effect)
	{
		DragPoint = point;
		effect = DropEffect;
		return 0;
	}

	int IDropTarget.DragLeave()
	{
		ResetDrag();
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log("Taskbar: the drag left the bar");
		}
		return 0;
	}

	int IDropTarget.Drop(OleDataObject data, uint keyState, NativePoint point, ref uint effect)
	{
		// Pin the same targets that were previewed on entry.
		var paths = DraggedPaths;
		DragPoint = point;
		effect = DropEffect;
		ResetDrag();
		if (paths.Count > 0)
		{
			FilesDropped?.Invoke(paths);
		}
		return 0;
	}

	private void ResetDrag()
	{
		IsDragOver = false;
		DraggedPaths = [];
	}

	private static IReadOnlyList<string> ReadDroppedPaths(OleDataObject data)
	{
		var paths = new List<string>();
		try
		{
			var payload = new DataObject(data);
			if (payload.GetDataPresent(DataFormats.FileDrop) && payload.GetData(DataFormats.FileDrop) is string[] files)
			{
				paths.AddRange(files);
			}
			if (paths.Count == 0 && payload.GetDataPresent(ShellIdListFormat) && payload.GetData(ShellIdListFormat) is MemoryStream stream)
			{
				foreach (byte[] idList in ShellIdListReader.ReadAbsoluteItemIdLists(stream.ToArray()))
				{
					var path = TaskbarItemLayout.NormalizeLauncherPath(ShellItemResolver.GetFileSystemPathFromIdList(idList));
					if (path is not null)
					{
						paths.Add(path);
					}
				}
			}
		}
		catch (Exception exception) when (exception is COMException or InvalidOperationException or OutOfMemoryException or ArgumentException or IOException)
		{
			AppLogger.Log("Taskbar: what was dragged over the bar could not be read: " + exception.Message);
		}
		return paths.Where(TaskbarItemLayout.IsLaunchableTarget)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList().AsReadOnly();
	}

	public void Dispose()
	{
		ResetDrag();
		_registration.Dispose();
	}
}
