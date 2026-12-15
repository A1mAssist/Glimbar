using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private sealed class PinnedTileDrag
		{
			public Border? HighlightedDropTarget;

			public required UniformGrid TileGrid;

			public required IReadOnlyList<Border> OriginalTiles;

			public int SourceTileIndex;

			public TaskbarRevealAnimation? DragState;

			public required DispatcherTimer PendingSlotTimer;

			public required AppLauncherPanel Launcher;

			public required Stopwatch DragStopwatch;

			public System.Windows.Point? PressPosition;

			internal void Attach()
			{
				PendingSlotTimer.Tick += OnPendingSlotTick;
				for (int index = 0; index < OriginalTiles.Count; index++)
				{
					int originalIndex = index;
					OriginalTiles[index].PreviewMouseLeftButtonDown += (_, e) =>
					{
						PressPosition = e.GetPosition(TileGrid);
						SourceTileIndex = originalIndex;
					};
				}
				TileGrid.MouseMove += OnMouseMove;
				TileGrid.MouseLeftButtonUp += OnMouseLeftButtonUp;
				TileGrid.LostMouseCapture += (_, _) => FinishDrag(false);
			}

			private void HighlightDropTarget(Border? target)
			{
				if (HighlightedDropTarget == target)
					return;
				if (HighlightedDropTarget is { } previous)
					previous.Background = System.Windows.Media.Brushes.Transparent;
				HighlightedDropTarget = target;
				if (target is not null)
					target.Background = _rowHoverBackgroundBrush;
			}

			private void PreviewSlot(int slot)
			{
				if (slot < 0)
					return;
				var tile = OriginalTiles[SourceTileIndex];
				TileGrid.Children.Remove(tile);
				TileGrid.Children.Insert(slot, tile);
			}

			private void OnPendingSlotTick(object? sender, EventArgs e)
			{
				PendingSlotTimer.Stop();
				if (DragState is not { } drag)
					return;
				PreviewSlot(drag.CommitPendingSlotIfDue(DragStopwatch.Elapsed));
				if (drag.HasPendingSlot())
					PendingSlotTimer.Start();
			}

			private void OnMouseMove(object sender, MouseEventArgs e)
			{
				if (PressPosition is not { } origin || SourceTileIndex < 0 || e.LeftButton != MouseButtonState.Pressed || _launcherDragActive)
					return;

				var position = e.GetPosition(TileGrid);
				if (DragState is null)
				{
					if (OriginalTiles.Count < 2 || (Math.Abs(position.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
						Math.Abs(position.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance))
						return;

					var tile = OriginalTiles[SourceTileIndex];
					bool canGroup = !StartFolder.HasFolderPrefix(Launcher._pinnedFolders[SourceTileIndex]);
					DragState = new TaskbarRevealAnimation(SourceTileIndex, OriginalTiles.Count, TileColumns, canGroup);
					DragStopwatch.Restart();
					Launcher._pressedRow = null;
					tile.Opacity = 0.45;
					tile.ToolTip = null;
					Launcher._dismissAction = () => FinishDrag(false);
					TileGrid.CaptureMouse();
				}

				int rows = (OriginalTiles.Count + TileColumns - 1) / TileColumns;
				int slot = DragState.UpdateDragPosition(position.X, position.Y,
					TileGrid.ActualWidth / TileColumns, TileGrid.ActualHeight / rows, DragStopwatch.Elapsed);
				HighlightDropTarget(DragState.DropOntoIndex >= 0 ? TileGrid.Children[DragState.DropOntoIndex] as Border : null);
				PreviewSlot(slot);
				PendingSlotTimer.Stop();
				if (DragState.HasPendingSlot())
					PendingSlotTimer.Start();
			}

			private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
			{
				PressPosition = null;
				if (DragState is null)
					return;
				e.Handled = true;
				FinishDrag(true);
			}

			private void FinishDrag(bool commit)
			{
				if (DragState is not { } drag)
					return;

				// Releasing capture can synchronously raise LostMouseCapture.
				DragState = null;
				PendingSlotTimer.Stop();
				Launcher._dismissAction = null;
				if (TileGrid.IsMouseCaptured)
					TileGrid.ReleaseMouseCapture();

				// Preview moves reorder the grid, but folder operations use the original tile indices.
				int targetIndex = HighlightedDropTarget is null ? -1 : OriginalTiles.ToList().IndexOf(HighlightedDropTarget);
				int slot = drag.GetDropTarget().Place;
				HighlightDropTarget(null);
				if (commit && targetIndex >= 0)
					Launcher.UpdatePinnedFolders(PinnedFolderLayout.DropAppOntoPin(Launcher._pinnedFolders, SourceTileIndex, targetIndex, GlimbarLocalization.Translate("Folder")));
				else if (commit && slot >= 0 && slot != SourceTileIndex)
					Launcher.UpdatePinnedFolders(TaskbarSlotSorter.MoveItem(Launcher._pinnedFolders, SourceTileIndex, slot));
				else
					Launcher.BuildHomeView();
			}
		}

		private void AttachTileGridInteractions(UniformGrid grid, IReadOnlyList<Border> tiles)
		{
			var drag = new PinnedTileDrag
			{
				TileGrid = grid,
				OriginalTiles = tiles,
				Launcher = this,
				SourceTileIndex = -1,
				DragStopwatch = new Stopwatch(),
				PendingSlotTimer = new DispatcherTimer { Interval = TaskbarRevealAnimation.PendingSlotDelay }
			};
			drag.Attach();
		}
	}
}
