using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

// Coordinates both kinds of tray drag without taking mouse capture away from the source window.
// A drag inside the overflow panel is owned by WPF; a drag from the bar only previews a target here.
internal sealed class IconFlyoutDrag
{
	private readonly Window _window;
	private readonly UniformGrid _grid;
	private readonly Dictionary<string, (Border Cell, FlyoutIcon Icon)> _cells;
	private readonly Action<FlyoutDragEvent> _notify;
	private nint _handle;
	private string? _key;
	private string _originalOrder = "";
	private bool _capturedSource;
	private bool _external;
	private string? _highlightedCell;
	private string? _externalBeforeKey;
	private PixelPoint _lastMovePoint;
	private bool _lastMoveInside;
	private bool _hasLastMove;
	private List<string>? _dragOrder;
	private int _currentIndex;
	private int _targetIndex;

	internal IconFlyoutDrag(Window window, UniformGrid grid, Dictionary<string, (Border Cell, FlyoutIcon Icon)> cells,
		Action<FlyoutDragEvent> notify)
	{
		_window = window;
		_grid = grid;
		_cells = cells;
		_notify = notify;
	}

	internal bool HasCapturedGesture => _capturedSource;
	internal bool IsActive => _key != null;

	private string OrderKey() => string.Join("\u001f", Order());

	private List<string> Order()
	{
		var order = new List<string>(_cells.Count);
		foreach (UIElement child in _grid.Children)
			foreach (var entry in _cells)
				if (ReferenceEquals(entry.Value.Cell, child)) { order.Add(entry.Key); break; }
		return order;
	}

	private Border BorderOf(string key) => _cells[key].Cell;

	private void ClearHighlight()
	{
		if (_highlightedCell == null) return;
		if (_cells.TryGetValue(_highlightedCell, out var cell))
		{
			cell.Cell.ClearValue(Border.BorderBrushProperty);
			cell.Cell.ClearValue(Border.BorderThicknessProperty);
		}
		_highlightedCell = null;
	}

	private void Highlight(string? key)
	{
		if (_highlightedCell == key) return;
		ClearHighlight();
		if (key == null || !_cells.TryGetValue(key, out var cell)) return;
		_highlightedCell = key;
		cell.Cell.BorderBrush = IslandWindowHost._accentBrush;
		cell.Cell.BorderThickness = new Thickness(1.5);
	}

	private void RestoreOrder()
	{
		if (_originalOrder.Length == 0) return;
		string[] order = _originalOrder.Split('\u001f');
		if (order.Length != _grid.Children.Count) return;
		_grid.Children.Clear();
		foreach (string key in order)
			if (_cells.TryGetValue(key, out var cell)) _grid.Children.Add(cell.Cell);
	}

	private void ResetVisuals()
	{
		foreach (var cell in _cells.Values)
		{
			cell.Cell.Opacity = 1.0;
			cell.Cell.RenderTransform = Transform.Identity;
			Panel.SetZIndex(cell.Cell, 0);
		}
		ClearHighlight();
		_dragOrder = null;
		_targetIndex = -1;
	}

	private static (int Columns, int Rows, double Width, double Height) CellGeometry(UniformGrid grid, int count)
	{
		int columns = Math.Max(1, Math.Min(grid.Columns > 0 ? grid.Columns : columnsDefault(count), count));
		int rows = Math.Max(1, (count + columns - 1) / columns);
		double width = grid.ActualWidth > 0 ? grid.ActualWidth / columns : grid.Width / columns;
		double height = grid.ActualHeight > 0 ? grid.ActualHeight / rows : grid.Height / rows;
		return (columns, rows, width, height);
	}

	private static int columnsDefault(int count) => Math.Min(5, count);

	private static (double X, double Y) SlotCenter(int index, int columns, double width, double height) =>
		((index % columns + 0.5) * width, (index / columns + 0.5) * height);

	private static void SetCellOffset(Border cell, double x, double y)
	{
		if (Math.Abs(x) < 0.01 && Math.Abs(y) < 0.01)
		{
			cell.RenderTransform = Transform.Identity;
			return;
		}
		if (cell.RenderTransform is not TranslateTransform transform)
		{
			transform = new TranslateTransform();
			cell.RenderTransform = transform;
		}
		transform.X = x;
		transform.Y = y;
	}

	// Show() creates the HWND; reading it in the constructor returns 0 and makes every
	// pointer position look like it left the popup, so resolve it on first hit test.
	private nint ResolveHandle()
	{
		if (_handle == 0)
			_handle = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
		return _handle;
	}

	private bool InsideWindow(PixelPoint point)
	{
		nint handle = ResolveHandle();
		if (_window.Visibility != Visibility.Visible || handle == 0 || !Win32NativeApi.GetWindowRect(handle, out NativeRect bounds)) return false;
		return bounds.ContainsPoint(point.X, point.Y);
	}

	private Point Local(PixelPoint point) => _grid.PointFromScreen(new Point(point.X, point.Y));

	private int NearestReorderIndex(Point local, int count, int columns, double width, double height)
	{
		double x = Math.Clamp(local.X, 0, Math.Max(0, width * columns - 0.01));
		double y = Math.Clamp(local.Y, 0, Math.Max(0, height * Math.Max(1, (count + columns - 1) / columns) - 0.01));
		int index = (int)(y / Math.Max(1, height)) * columns + (int)(x / Math.Max(1, width));
		return Math.Clamp(index, 0, Math.Max(0, count - 1));
	}

	private int InsertionIndex(Point local, int count, int columns, double width, double height)
	{
		int rows = Math.Max(1, (count + columns - 1) / columns);
		double x = Math.Clamp(local.X, 0, Math.Max(0, width * columns - 0.01));
		double y = Math.Clamp(local.Y, 0, Math.Max(0, height * rows - 0.01));
		return Math.Clamp((int)(y / Math.Max(1, height)) * columns + (int)(x / Math.Max(1, width)), 0, count);
	}

	internal bool Begin(string key, PixelPoint point)
	{
		if (!_cells.TryGetValue(key, out var cell)) return false;
		List<string> order = Order();
		int currentIndex = order.IndexOf(key);
		if (currentIndex < 0) return false;
		ResetExternal();
		if (_capturedSource) ResetVisuals();
		_key = key;
		_capturedSource = true;
		_external = false;
		_originalOrder = OrderKey();
		_dragOrder = order;
		_currentIndex = currentIndex;
		_targetIndex = _currentIndex;
		cell.Cell.RenderTransform = new TranslateTransform();
		cell.Cell.Opacity = 0.94;
		Panel.SetZIndex(cell.Cell, 100);
		_hasLastMove = false;
		_notify(new FlyoutDragEvent(key, point, FlyoutDragPhase.Start));
		return true;
	}

	internal void Move(string key, PixelPoint point)
	{
		if (!_capturedSource || _key != key || !_cells.TryGetValue(key, out var cell)) return;
		bool inside = InsideWindow(point);
		Point local = Local(point);
		if (inside)
		{
			List<string> order = _dragOrder ??= Order();
			int count = order.Count;
			var geometry = CellGeometry(_grid, count);
			int target = Math.Clamp(NearestReorderIndex(local, count, geometry.Columns, geometry.Width, geometry.Height),
				0, Math.Max(0, count - 1));
			_targetIndex = target;
			_currentIndex = order.IndexOf(key);
			if (_currentIndex < 0) return;
			var currentCenter = SlotCenter(_currentIndex, geometry.Columns, geometry.Width, geometry.Height);
			SetCellOffset(cell.Cell, local.X - currentCenter.X, local.Y - currentCenter.Y);
			for (int index = 0; index < count; index++)
			{
				if (index == _currentIndex || !_cells.TryGetValue(order[index], out var other)) continue;
				int previewIndex = index;
				if (_currentIndex < target && index > _currentIndex && index <= target)
					previewIndex = index - 1;
				else if (target < _currentIndex && index >= target && index < _currentIndex)
					previewIndex = index + 1;
				var center = SlotCenter(index, geometry.Columns, geometry.Width, geometry.Height);
				var previewCenter = SlotCenter(previewIndex, geometry.Columns, geometry.Width, geometry.Height);
				SetCellOffset(other.Cell, previewCenter.X - center.X, previewCenter.Y - center.Y);
			}
			cell.Cell.Opacity = 0.94;
		}
		else
		{
			// Keep the source tile visible while the pointer is outside the panel.
			// Zero opacity made the dragged icon vanish as soon as it left the popup.
			SetCellOffset(cell.Cell, 0, 0);
			if (_dragOrder != null)
				foreach (string otherKey in _dragOrder)
					if (otherKey != key && _cells.TryGetValue(otherKey, out var other))
						other.Cell.RenderTransform = Transform.Identity;
			_targetIndex = _currentIndex;
			cell.Cell.Opacity = 0.55;
		}
		if (!_hasLastMove || inside != _lastMoveInside || !inside || point.X != _lastMovePoint.X || point.Y != _lastMovePoint.Y)
			_notify(new FlyoutDragEvent(key, point, FlyoutDragPhase.Move, inside));
		_lastMovePoint = point;
		_lastMoveInside = inside;
		_hasLastMove = true;
	}

	internal void End(string key, PixelPoint point)
	{
		if (!_capturedSource || _key != key) return;
		bool inside = InsideWindow(point);
		List<string> order = new(_dragOrder ?? Order());
		int sourceIndex = order.IndexOf(key);
		string? beforeKey = null;
		if (inside && sourceIndex >= 0)
		{
			order.RemoveAt(sourceIndex);
			int insertion = Math.Clamp(_targetIndex < 0 ? sourceIndex : _targetIndex, 0, order.Count);
			order.Insert(insertion, key);
			int next = order.IndexOf(key) + 1;
			if (next < order.Count) beforeKey = order[next];
		}
		_capturedSource = false;
		_key = null;
		ResetVisuals();
		if (!inside) RestoreOrder();
		else if (order.Count == _grid.Children.Count)
		{
			// Keep the committed visual order until the main loop publishes the same order.
			// Children are only reordered here, after mouse capture has been released.
			_grid.Children.Clear();
			foreach (string orderKey in order)
				if (_cells.TryGetValue(orderKey, out var cell)) _grid.Children.Add(cell.Cell);
		}
		_originalOrder = "";
		_dragOrder = null;
		_notify(new FlyoutDragEvent(key, point, FlyoutDragPhase.End, inside, beforeKey));
	}

	internal void CancelCaptured()
	{
		if (!_capturedSource) return;
		string key = _key ?? "";
		_capturedSource = false;
		_key = null;
		ResetVisuals();
		RestoreOrder();
		_originalOrder = "";
		_dragOrder = null;
		_notify(new FlyoutDragEvent(key, default, FlyoutDragPhase.Cancel));
	}

	internal void BeginExternal(string key)
	{
		ResetExternal();
		_key = key;
		_external = true;
		_originalOrder = OrderKey();
	}

	internal void UpdateExternal(string key, PixelPoint point)
	{
		if (!_external || _key != key) return;
		if (!InsideWindow(point))
		{
			ClearHighlight();
			_externalBeforeKey = null;
			return;
		}
		var order = Order();
		int count = order.Count;
		var geometry = CellGeometry(_grid, count);
		int rank = InsertionIndex(Local(point), count, geometry.Columns, geometry.Width, geometry.Height);
		_externalBeforeKey = rank < count ? order[rank] : null;
		Highlight(rank < count ? order[rank] : order.Count > 0 ? order[^1] : null);
	}

	internal FlyoutDropResult ResolveExternal(string key, PixelPoint point)
	{
		if (_capturedSource || !InsideWindow(point)) return default;
		var order = Order();
		var geometry = CellGeometry(_grid, order.Count);
		int rank = InsertionIndex(Local(point), order.Count, geometry.Columns, geometry.Width, geometry.Height);
		return new FlyoutDropResult(true, rank < order.Count ? order[rank] : null);
	}

	internal void ResetExternal()
	{
		if (!_external) return;
		ClearHighlight();
		_external = false;
		_externalBeforeKey = null;
		if (!_capturedSource) _key = null;
	}

	// Called before rebuilding cells. Restore source order first so removed/added icons never leave a gap.
	internal void ResetForRebuild()
	{
		if (_capturedSource) return;
		if (_external) ResetExternal();
		ResetVisuals();
		_originalOrder = "";
		_key = null;
		_dragOrder = null;
	}

	internal void Close()
	{
		_capturedSource = false;
		_external = false;
		_key = null;
		ClearHighlight();
		_dragOrder = null;
	}

	internal static void BeginExternalDrag(string key) => UiDispatcher.Post(() => IslandWindowHost._iconFlyoutDrag?.BeginExternal(key));

	internal static void UpdateExternalDrag(string key, PixelPoint point) => UiDispatcher.Post(() => IslandWindowHost._iconFlyoutDrag?.UpdateExternal(key, point));

	internal static void EndExternal() => UiDispatcher.Post(() => IslandWindowHost._iconFlyoutDrag?.ResetExternal());

	internal static FlyoutDropResult Resolve(string key, PixelPoint point)
	{
		IconFlyoutDrag? drag = IslandWindowHost._iconFlyoutDrag;
		if (drag == null) return default;
		try
		{
			return UiDispatcher.Dispatcher.CheckAccess() ? drag.ResolveExternal(key, point)
				: UiDispatcher.Dispatcher.Invoke(() => drag.ResolveExternal(key, point));
		}
		catch (Exception exception) when (exception is InvalidOperationException or System.Threading.Tasks.TaskCanceledException)
		{
			return default;
		}
	}
}
