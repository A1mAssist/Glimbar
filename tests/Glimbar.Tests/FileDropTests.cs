using System.Windows;
using Glimbar.Widgets;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class FileDropTests
{
	// Use the same native window path as the overlay. WPF manages its own OLE targets.
	private sealed class DropWindow : IDisposable
	{
		public nint Handle { get; } = Win32NativeApi.CreateWindowEx(0, "Static", "Drop test", 0x80000000,
			0, 0, 40, 30, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);

		public void Dispose() => Win32NativeApi.DestroyWindow(Handle);
	}

	[Fact]
	public void DragSourceKeepsDraggingUntilReleaseOrEscape()
	{
		IDropSource source = new ShelfFileDragDrop.ShelfDropSource();
		Assert.Equal(new Guid("00000121-0000-0000-C000-000000000046"), typeof(IDropSource).GUID);
		Assert.Equal(new Guid("00000122-0000-0000-C000-000000000046"), typeof(IDropTarget).GUID);
		Assert.Equal(0, source.QueryContinueDrag(false, (uint)(DragDropKeyStates.LeftMouseButton | DragDropKeyStates.ShiftKey)));
		Assert.Equal(0x40100, source.QueryContinueDrag(false, 0));
		Assert.Equal(0x40101, source.QueryContinueDrag(true, 0));
		Assert.Equal(0x40102, source.GiveFeedback(0));
		Assert.False(ShelfFileDragDrop.StartDrag([]));
	}

	[Fact]
	public async Task TaskbarLinksOnlyDistinctLaunchersAndClearsPreviewBeforeDelivery()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			using var log = new ServiceLogCapture();
			using var window = new DropWindow();
			Assert.NotEqual(0, window.Handle);
			using var taskbar = new TaskbarFileDropTarget(window.Handle);
			Assert.DoesNotContain(log.Messages, entry => entry.Contains("failed"));
			IDropTarget target = taskbar;
			var data = new DataObject(DataFormats.FileDrop, new[] { @"C:\A.lnk", @"C:\a.LNK", @"C:\B.txt", @"C:\C.exe" });
			uint effect = 0;
			string[] expected = [@"C:\A.lnk", @"C:\C.exe"];
			var drops = new List<IReadOnlyList<string>>();
			taskbar.FilesDropped += paths =>
			{
				Assert.False(taskbar.IsDragOver);
				Assert.Empty(taskbar.DraggedPaths);
				drops.Add(paths);
			};
			Assert.Equal(0, target.DragEnter(data, 0, default, ref effect));
			Assert.Equal((uint)DragDropEffects.Link, effect);
			Assert.True(taskbar.IsDragOver);
			Assert.Equal(expected, taskbar.DraggedPaths);
			target.DragOver(0, new NativePoint { X = -20, Y = 60 }, ref effect);
			Assert.Equal((-20, 60), (taskbar.DragPoint.X, taskbar.DragPoint.Y));
			target.DragLeave();
			Assert.False(taskbar.IsDragOver);
			Assert.Empty(taskbar.DraggedPaths);
			Assert.Empty(drops);
			target.DragEnter(data, 0, default, ref effect);
			target.Drop(data, 0, default, ref effect);
			Assert.Equal(expected, Assert.Single(drops));
			Assert.Equal((uint)DragDropEffects.Link, effect);
		});
	}

	[Fact]
	public async Task ShelfIgnoresTextAndResetsHoverOnLeaveOrCopy()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			using var log = new ServiceLogCapture();
			using var window = new DropWindow();
			Assert.NotEqual(0, window.Handle);
			using (var shelf = new ShelfFileDragDrop(window.Handle))
			{
				IDropTarget target = shelf;
				var hover = new List<bool>();
				var drops = new List<IReadOnlyList<string>>();
				shelf.DragOverChanged += hover.Add;
				shelf.FilesDropped += drops.Add;
				uint effect = 1;
				target.DragEnter(new DataObject(DataFormats.Text, "hello"), 0, default, ref effect);
				Assert.Equal(0u, effect);
				target.DragLeave();
				Assert.Empty(hover);
				var data = new DataObject(DataFormats.FileDrop, new[] { @"C:\notes.txt", " " });
				target.DragEnter(data, 0, default, ref effect);
				target.DragLeave();
				target.DragEnter(data, 0, default, ref effect);
				target.DragOver(0, default, ref effect);
				Assert.Equal((uint)DragDropEffects.Copy, effect);
				target.Drop(data, 0, default, ref effect);
				Assert.Equal((uint)DragDropEffects.Copy, effect);
				Assert.Equal(new[] { true, false, true, false }, hover);
				Assert.Equal(@"C:\notes.txt", Assert.Single(Assert.Single(drops)));
			}
			using var replacement = new ShelfFileDragDrop(window.Handle);
			Assert.DoesNotContain(log.Messages, entry => entry.Contains("failed"));
		});
	}
}
