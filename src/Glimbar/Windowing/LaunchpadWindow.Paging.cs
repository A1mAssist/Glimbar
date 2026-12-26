using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	private const int WarmPageBudget = 12;
	private int _direction = 1;
	private bool _warmQueued;
	private Grid? _previousStrip;

	private sealed class TilePage : UniformGrid
	{
		internal bool Sparse;
		internal bool Passing;

		protected override Size ArrangeOverride(Size size)
		{
			if (!Sparse) return base.ArrangeOverride(size);
			// Before warmup finishes, place just the exposed columns in their final cells.
			double width = size.Width / Columns, height = size.Height / Rows;
			foreach (Button tile in Children)
			{
				int slot = (int)tile.Tag % (Rows * Columns);
				tile.Arrange(new Rect(slot % Columns * width, slot / Columns * height, width, height));
			}
			return size;
		}
	}

	private void AddPage(TilePage grid, int page)
	{
		grid.Tag = page;
		grid.RenderTransform = new TranslateTransform(page * _stride, 0);
		grid.IsHitTestVisible = page == _page;
		_strip.Children.Add(grid);
	}

	private TilePage? FindPage(int page, Grid? strip = null)
	{
		strip ??= _strip;
		for (int i = 0; i < strip.Children.Count; i++)
			if (strip.Children[i] is TilePage grid && (int)grid.Tag == page) return grid;
		return null;
	}

	private TilePage GetPage(int page)
	{
		if (FindPage(page) is { } existing) return existing;
		if (_previousStrip != null && _strip.Children.Count + _previousStrip.Children.Count >= WarmPageBudget)
		{
			_pageHost.Children.Remove(_previousStrip);
			_previousStrip = null;
		}
		if (_strip.Children.Count >= WarmPageBudget) EvictDistantPage();
		var added = new TilePage { Columns = _tiles.Columns, Rows = _tiles.Rows };
		AddPage(added, page);
		return added;
	}

	private void PrepareEdge(int page, double position)
	{
		var grid = FindPage(page);
		if (grid?.Children.Count == Math.Min(PageSize, _results.Count - page * PageSize)) return;
		// The opening zoom can reveal slightly more than the untransformed viewport.
		double viewport = InFolder ? _strip.Width : _content.ActualWidth / _content.RenderTransform.Value.M11;
		double exposed = (viewport + _strip.Width) / 2 - Math.Abs(page - position) * _stride;
		// A small spring overshoot exposes only the transparent margin, not another column.
		if (exposed + 1 < (_cell.Width - TileWidth) / 2) return;
		if (_panRendering && Math.Abs(page - _page) > 1 && (grid == null || grid.Children.Count <= 1))
		{
			// Rebind a fly-by page only after it has left the viewport. Keep settled pages for reversals.
			for (int i = 0; i < _strip.Children.Count; i++)
			{
				var passed = (TilePage)_strip.Children[i];
				if (!passed.Passing || Math.Abs((int)passed.Tag - position) <= 1 || passed == _press?.Tile.Parent) continue;
				if (grid != null) RemovePage(_strip.Children.IndexOf(grid));
				_readyIcons.Remove(passed);
				passed.Tag = page;
				((TranslateTransform)passed.RenderTransform).X = page * _stride;
				ReconcileTiles(passed, page * PageSize);
				passed.Sparse = false;
				return;
			}
			grid ??= GetPage(page);
			grid.Passing = true;
		}
		grid ??= GetPage(page);
		int columns = Math.Clamp((int)Math.Ceiling((exposed + 1) / _cell.Width), 1, grid.Columns);
		FillPage(grid, PageSize, page > position ? columns : -columns);
	}

	private bool FillPage(TilePage grid, int batch, int edgeColumns = 0)
	{
		int first = (int)grid.Tag * PageSize;
		int count = Math.Min(PageSize, _results.Count - first);
		var children = grid.Children;
		if (children.Count < count)
		{
			// Keep row-major order even if the first input arrives before the background batches.
			int at = grid.Sparse ? 0 : children.Count;
			for (int slot = at; slot < count && batch > 0; slot++)
			{
				if (at < children.Count && (int)((Button)children[at]).Tag == first + slot) { at++; continue; }
				if (edgeColumns > 0 && slot % grid.Columns >= edgeColumns ||
					edgeColumns < 0 && slot % grid.Columns < grid.Columns + edgeColumns) continue;
				var tile = BuildTile(first + slot);
				children.Insert(at++, tile);
				if (first + slot == _selection) Highlight(tile);
				batch--;
			}
		}
		grid.Sparse = (grid.Sparse || edgeColumns != 0) && children.Count < count;
		if (grid == _tiles && children.Count == count) _catalog.PrioritizeIcons(_results, first, count);
		return children.Count < count;
	}

	// Complete the destination before warming its two neighbours.
	private void QueueWarmup()
	{
		if (_warmQueued) return;
		_warmQueued = true;
		Dispatcher.InvokeAsync(() =>
		{
			_warmQueued = false;
			if (_closed || Dismissing) return;
			if (!IsPanMoving && _readyIcons.Count != 0)
				CommitIcons(_readyIcons.Keys.First());
			if (Warm(_page) || Warm(_page + _direction) || Warm(_page - _direction) ||
				(!IsPanMoving && _readyIcons.Count != 0)) QueueWarmup();
		}, DispatcherPriority.Background);

		bool Warm(int page)
		{
			if (page < 0 || page * PageSize >= _results.Count) return false;
			var grid = GetPage(page);
			grid.Passing = false;
			return grid.Children.Count < Math.Min(PageSize, _results.Count - page * PageSize) && FillPage(grid, 4);
		}
	}

	private void FinishPaging()
	{
		CommitIcons(_tiles);
		if (_results.Count > PageSize || _readyIcons.Count != 0) QueueWarmup();
	}

	private void ShowPage(int page, double? scrollPosition = null, double? carryVelocity = null)
	{
		int previous = _page;
		double from = _pan.X, to = -page * _stride;
		bool jump = Math.Abs(page - previous) > 1 && Math.Abs(from - to) > _stride;
		if (page != previous)
		{
			_direction = Math.Sign(page - previous);
			_tiles.IsHitTestVisible = false;
			_page = page;
			_tiles = GetPage(page);
			_tiles.Passing = false;
			// A wheel burst can target many pages before the first frame. Keep the anchor live;
			// warm the rest in batches and synchronously fill any exposed columns on each frame.
			bool offscreen = _animate && _ghost == null && !jump && scrollPosition == null && Math.Abs(from - to) >= _stride;
			FillPage(_tiles, offscreen ? 1 : PageSize);
			_tiles.IsHitTestVisible = true;
			UpdateHighlights();
			DrawDots((_results.Count + PageSize - 1) / PageSize);
			QueueWarmup();
		}

		if (scrollPosition is double offset)
		{
			// Follow precision input directly; release momentum takes over when packets stop.
			FollowPanInput(-offset * _stride);
			PrepareEdge(page, offset);
			if (offset != page) PrepareEdge(page + Math.Sign(offset - page), offset);
			return;
		}
		if (!_animate || _ghost != null || jump)
		{
			ResetPan(to);
			if (_animate && _ghost == null && jump) _strip.BeginAnimation(OpacityProperty, Tween(0.45, 1, 130));
			FinishPaging();
		}
		else StartPanSpring(to, carryVelocity ?? (_panRendering ? _panSpring.Velocity : 0));
	}

	private void EvictDistantPage()
	{
		// During a burst the spring can be many pages behind its target.
		double position = -_pan.X / _stride;
		int farthest = -1, distance = 0;
		for (int i = 0; i < _strip.Children.Count; i++)
		{
			var grid = (UniformGrid)_strip.Children[i];
			int page = (int)grid.Tag;
			if (Math.Abs(page - position) <= 1 || grid == _press?.Tile.Parent) continue;
			if (Math.Abs(page - _page) > distance) (farthest, distance) = (i, Math.Abs(page - _page));
		}
		RemovePage(farthest);
	}

	private void RemovePage(int index)
	{
		_readyIcons.Remove((UniformGrid)_strip.Children[index]);
		_strip.Children.RemoveAt(index);
	}

	private void ReuseSearchPage(int columns, int rows)
	{
		// When a search replaces the whole page, keep one settled layout for a quick return.
		// Overlapping or still-loading results keep their live buttons and requests instead.
		int startIndex = _page * columns * rows;
		if (_previousStrip != null && FindPage(_page, _previousStrip) is { } saved &&
			saved.Columns == columns && saved.Rows == rows && Matches(saved, startIndex))
		{
			SwitchTo(_previousStrip, saved);
		}
		else if (_previousStrip == null && Searching && _tiles.Children.Count == PageSize && CanKeepStrip() &&
			(_results.Count == 0 || ((TileButton)_tiles.Children[0]).Entry != _results[0]) &&
			Matches(_tiles, (int)_tiles.Tag * PageSize, _items) &&
			!_tiles.Children.Cast<TileButton>().Select(t => t.Entry).Intersect(_results.Take(columns * rows)).Any())
		{
			SwitchTo(new Grid { RenderTransform = _pan }, new TilePage());
			AddPage(_tiles, _page);
		}
		_tiles = FindPage(_page) ?? _tiles;
		for (int i = _strip.Children.Count - 1; i >= 0; i--)
		{
			var grid = (UniformGrid)_strip.Children[i];
			if (grid == _tiles) continue;
			int start = (int)grid.Tag * columns * rows;
			if (grid.Columns != columns || grid.Rows != rows || start >= _results.Count || !Matches(grid, start))
				RemovePage(i);
			else grid.IsHitTestVisible = false;
		}
		_tiles.Columns = columns;
		_tiles.Rows = rows;
		_tiles.Tag = _page;
		((TranslateTransform)_tiles.RenderTransform).X = _page * _stride;
		_tiles.IsHitTestVisible = true;
		int first = _page * PageSize;
		_tiles.Passing = false;
		if (!Matches(_tiles, first)) ReconcileTiles(_tiles, first);
		if (Searching) RetryFailedIcons();

		bool CanKeepStrip() => _strip.Children.Count <= 2 && _readyIcons.Count == 0 && _pendingIcons == 0;

		void SwitchTo(Grid next, TilePage page)
		{
			next.Width = _strip.Width;
			next.Height = _strip.Height;
			_previousStrip = CanKeepStrip() && _tiles.Children.Count > 0 ? _strip : null;
			if (_previousStrip != null)
			{
				_previousStrip.IsHitTestVisible = false;
				_previousStrip.Visibility = Visibility.Hidden;
			}
			else
			{
				_readyIcons.Clear();
				_pageHost.Children.Remove(_strip);
			}
			_strip = next;
			_tiles = page;
			if (_strip.Parent == null) _pageHost.Children.Add(_strip);
			_strip.Visibility = Visibility.Visible;
			_strip.IsHitTestVisible = true;
		}

		bool Matches(UniformGrid grid, int start, IReadOnlyList<string>? entries = null)
		{
			entries ??= _results;
			foreach (TileButton tile in grid.Children)
			{
				if (start >= entries.Count || (int)tile.Tag != start || tile.Entry != entries[start]) return false;
				start++;
			}
			return true;
		}
	}

	private void ReconcileTiles(TilePage page, int first)
	{
		// Reserve exact matches first so a moved app keeps both its button and its outstanding icon request.
		var children = page.Children;
		var previous = new Dictionary<string, TileButton>(children.Count, StringComparer.Ordinal);
		foreach (TileButton tile in children) previous.Add(tile.Entry, tile);
		var next = new TileButton?[Math.Min(PageSize, _results.Count - first)];
		for (int i = 0; i < next.Length; i++) previous.Remove(_results[first + i], out next[i]);
		using var spare = previous.Values.Where(t => !StartFolder.HasFolderPrefix(t.Entry)).GetEnumerator();
		for (int i = 0; i < next.Length; i++)
		{
			var tile = next[i];
			string entry = _results[first + i];
			if (tile == null && !StartFolder.HasFolderPrefix(entry) && spare.MoveNext())
			{
				tile = spare.Current;
				tile.Rebind(entry, _names[entry]);
				_ = FillIconAsync(tile.Icon, entry, tile);
			}
			tile ??= BuildTile(first + i);
			tile.Tag = first + i;
			if (i < children.Count && children[i] == tile) continue;
			if (tile.Parent != null) children.Remove(tile);
			children.Insert(i, tile);
		}
		if (children.Count > next.Length) children.RemoveRange(next.Length, children.Count - next.Length);
	}
}
