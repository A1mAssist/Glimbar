using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	private TextBox? _rename;
	private Grid? _menu;
	private (Button Tile, int Index, Point Origin)? _press;
	private Border? _ghost;
	private int _target = -1;
	private bool _group;

	private void Save(IReadOnlyList<string> items, int select)
	{
		_items = items;
		_searchIndex = null;
		if (Searching) _beforeSearch = (0, -1);
		_save(items);
		Refresh(select);
		_search.Focus();
	}

	private void AddManual(string path)
	{
		_names[path] = Path.GetFileNameWithoutExtension(path);
		_manual.Add(path);
	}

	private void BeginRename(int index)
	{
		if (index < 0 || index >= _items.Count || StartFolder.ParseEntry(_items[index]) is not { } folder) return;
		if (!InFolder) Open(index);
		if (_folderTitle == null) return;
		var input = CreateInput(20);
		input.Text = folder.Name;
		input.TextAlignment = TextAlignment.Center;
		input.Background = _panelFill;
		input.MaxLength = 64;
		input.Margin = new Thickness(8, 0, 8, 0);
		Grid.SetColumn(input, 1);
		AutomationProperties.SetName(input, Translate("Rename"));
		_rename = input;
		_folderTitle.Children[0].Visibility = Visibility.Hidden;
		_folderTitle.Children.Add(input);
		input.LostKeyboardFocus += (_, _) => FinishRename(cancel: false);
		input.Focus();
		input.SelectAll();
	}

	private void FinishRename(bool cancel)
	{
		if (_rename == null) return;
		string name = StartFolder.SanitizeName(_rename.Text);
		_rename = null;
		if (!cancel && name.Length > 0) Save(PinnedFolderLayout.RenameFolder(_items, _folder, name), _selection);
		else { RenderPage(); _search.Focus(); }
	}

	private void MoveOut(string path)
	{
		int index = _folder;
		_folder = -1;
		Save(PinnedFolderLayout.MoveAppOutOfFolder(_items, index, path), index + 1);
	}

	private void LaunchFolder(int index)
	{
		if (Dismissing || _closed || _picking || Searching || _rename != null || _addPanel != null ||
			index < 0 || index >= _items.Count || StartFolder.ParseEntry(_items[index]) is not { } folder) return;
		// Merge has already removed missing and duplicate targets. Use the same launch route as a single tile.
		Dismiss("launch-folder", restore: false);
		foreach (string app in folder.Apps)
			if (_names.ContainsKey(app)) _launch(app);
	}

	private void OnMenu(object sender, MouseButtonEventArgs e)
	{
		if (_addPanel != null || _header.IsMouseOver || _loading || _press != null || _rename != null) return;
		e.Handled = true;
		CloseMenu();
		var commands = new List<(TrayMenuItem Item, Action Run)>();
		void Add(string name, GlimbarIcon icon, Action action) =>
			commands.Add((new TrayMenuItem(commands.Count, Translate(name), icon: icon), action));
		if (_tiles.Children.OfType<Button>().FirstOrDefault(tile => tile.IsMouseOver) is { Tag: int index })
		{
			string entry = _results[index];
			Add("Open", GlimbarIcon.ExternalLink, () => Open(index));
			if (StartFolder.ParseEntry(entry) is { } folder)
			{
				Add(TranslateFormat("Launch all ({0})", folder.Apps.Count), GlimbarIcon.Play, () => LaunchFolder(index));
				Add("Rename", GlimbarIcon.Pencil, () => BeginRename(index));
				Add("Ungroup", GlimbarIcon.LayoutGrid, () => Save(PinnedFolderLayout.UngroupFolder(_items, index), index));
			}
			if (InFolder) Add("Remove from folder", GlimbarIcon.ArrowLeft, () => MoveOut(entry));
			else if (!Searching && index > 0) Add("Move to front", GlimbarIcon.ArrowBigUpDash, () => Save(LaunchpadLayout.Move(_items, index, 0), 0));
			if (_manual.Contains(entry))
			{
				Add("Remove from Launchpad", GlimbarIcon.Minus, () =>
				{
					_names.Remove(entry);
					_manual.Remove(entry);
					_folder = -1;
					Save(PinnedFolderLayout.RemoveApp(_items, entry), -1);
				});
			}
		}
		else if (InFolder) Add("Rename", GlimbarIcon.Pencil, () => BeginRename(_folder));
		else Add("Add app", GlimbarIcon.Plus, ShowAddPanel);

		var point = e.GetPosition(_content);
		var card = _menus.CreateTrayMenuCard(commands.Select(c => c.Item).ToArray(), _animate,
			_content.ActualWidth, _content.ActualHeight, (id, _) => { CloseMenu(); commands[id].Run(); });
		var size = _menus.MeasureTrayMenuCard(card);
		card.HorizontalAlignment = HorizontalAlignment.Left;
		card.VerticalAlignment = VerticalAlignment.Top;
		card.Margin = new Thickness(Math.Max(0, Math.Min(point.X, _content.ActualWidth - size.Width - 8)),
			Math.Max(0, Math.Min(point.Y, _content.ActualHeight - size.Height - 8)), 0, 0);
		_menu = new Grid { Background = Brushes.Transparent, Children = { card } };
		_menu.MouseLeftButtonDown += (_, args) => { if (args.OriginalSource == _menu) CloseMenu(); args.Handled = true; };
		_content.Children.Add(_menu);
	}

	private void CloseMenu()
	{
		if (_menu == null) return;
		_content.Children.Remove(_menu);
		_menu = null;
	}

	private void Press(Button tile, Point origin)
	{
		if (_rename != null) { FinishRename(cancel: false); return; }
		// Own capture from press to release so crossing a page never turns a drag into a click.
		if (!CaptureMouse()) return;
		if (_animate) tile.RenderTransform = new ScaleTransform(0.95, 0.95);
		_press = (tile, (int)tile.Tag, origin);
	}

	private void OnDrag(object sender, MouseEventArgs e)
	{
		if (_press is not { } press || Searching) return;
		if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
		var point = e.GetPosition(_content);
		if (_ghost == null)
		{
			if ((point - press.Origin).Length < 7) return;
			press.Tile.RenderTransform = Transform.Identity;
			_ghost = new Border
			{
				Width = press.Tile.ActualWidth, Height = press.Tile.ActualHeight, IsHitTestVisible = false,
				HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
				Background = new VisualBrush((Visual)press.Tile.Content), RenderTransform = new TranslateTransform()
			};
			_content.Children.Add(_ghost);
		}
		var offset = (TranslateTransform)_ghost.RenderTransform;
		offset.X = point.X - _ghost.Width / 2;
		offset.Y = point.Y - _ghost.Height * 0.4;
		(_target, _group) = DropTarget(e.GetPosition(_tiles), press.Index);
		UpdateHighlights();
	}

	private (int Index, bool Group) DropTarget(Point location, int source)
	{
		if (location.X < 0 || location.Y < 0 || location.X >= _tiles.ActualWidth || location.Y >= _tiles.ActualHeight)
			return (-1, false);
		double x = location.X * _tiles.Columns / _tiles.ActualWidth;
		double y = location.Y * _tiles.Rows / _tiles.ActualHeight;
		int index = _page * PageSize + (int)y * _tiles.Columns + (int)x;
		if (index >= _results.Count) return (_results.Count - 1, false);
		bool group = !InFolder && source != index && !StartFolder.HasFolderPrefix(_results[source]) &&
			Math.Abs(x % 1 - 0.5) < 0.24 && Math.Abs(y % 1 - 0.41) < 0.29;
		return (index, group);
	}

	private void OnRelease(object sender, MouseButtonEventArgs e)
	{
		if (_press is not { } press) return;
		e.Handled = true;
		if (_ghost != null) DropTile(press.Index, e.GetPosition(_tiles));
		else
		{
			bool inside = new Rect(press.Tile.RenderSize).Contains(e.GetPosition(press.Tile));
			EndDrag();
			if (inside) Open(press.Index);
		}
	}

	internal void DropTile(int source, Point position)
	{
		var (to, group) = DropTarget(position, source);
		EndDrag();
		if (to == source) return;
		if (InFolder)
		{
			if (to < 0) { MoveOut(_results[source]); return; }
			var items = _items.ToArray();
			var folder = StartFolder.ParseEntry(items[_folder])!;
			items[_folder] = (folder with { Apps = LaunchpadLayout.Move(folder.Apps, source, to) }).EncodeEntry();
			Save(items, to);
		}
		else if (group)
		{
			var items = PinnedFolderLayout.DropAppOntoPin(_items, source, to, Translate("Folder"));
			Save(items, source < to ? to - 1 : to);
		}
		else if (to >= 0) Save(LaunchpadLayout.Move(_items, source, to), to);
	}

	private void EndDrag()
	{
		if (_press is not { } press) return;
		_press = null;
		press.Tile.RenderTransform = Transform.Identity;
		ReleaseMouseCapture();
		if (_ghost == null) return;
		_content.Children.Remove(_ghost);
		_ghost = null;
		_target = -1;
		UpdateHighlights();
	}
}
