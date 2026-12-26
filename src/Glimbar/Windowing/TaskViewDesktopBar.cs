using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed class TaskViewDesktopBar : Grid
{
	private readonly WindowControlFactory _controls;
	private readonly ControlTemplate _buttonTemplate;
	private readonly TaskViewSession _session;
	private readonly ScrollViewer _scroll;
	private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
	private readonly Button _add;
	private readonly Button _native;
	private readonly Button _restore;
	private Border? _drop;
	private TextBox? _editor;
	private ThemeService Theme => _controls.Theme;
	internal bool Editing => _editor != null;
	internal bool CanMove { get; private set; }

	internal TaskViewDesktopBar(WindowControlFactory controls, TaskViewSession session, ControlTemplate buttonTemplate)
	{
		_controls = controls;
		_buttonTemplate = buttonTemplate;
		_session = session;
		Height = 76;
		VerticalAlignment = VerticalAlignment.Top;
		Margin = new Thickness(24, 4, 24, 0);
		ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		ColumnDefinitions.Add(new ColumnDefinition());
		ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		title.Children.Add(controls.CreateGlimbarIconShape(GlimbarIcon.LayoutGrid, 22, Theme.AccentTextBrush));
		title.Children.Add(new TextBlock { Text = Translate("Task view"), FontSize = 17, FontWeight = FontWeights.SemiBold,
			VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 18, 0) });
		Children.Add(title);
		_scroll = new ScrollViewer { Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
			VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
		_scroll.PreviewMouseWheel += (_, e) =>
		{
			_scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
			e.Handled = true;
		};
		_add = Icon(GlimbarIcon.Plus, "New desktop", () =>
		{
			_session.ChangeDesktop(service => service.Create());
			_scroll.ScrollToRightEnd();
		});
		var group = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		DockPanel.SetDock(_add, Dock.Right);
		group.Children.Add(_add);
		group.Children.Add(_scroll);
		SetColumn(group, 1);
		Children.Add(group);
		var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
		var save = WorkspaceButton(GlimbarIcon.Bookmark, "Save workspace",
			"Replace the saved workspace with the window positions and sizes on this desktop, across all displays.", session.SaveWorkspace);
		_restore = WorkspaceButton(GlimbarIcon.Refresh, "Restore workspace",
			"Restore windows still open on this desktop. Closed apps won't reopen.", session.RestoreWorkspace);
		right.Children.Add(save);
		right.Children.Add(_restore);
		RefreshWorkspace();
		_native = Icon(GlimbarIcon.ExternalLink, "Windows task view", session.Native);
		right.Children.Add(_native);
		right.Children.Add(Icon(GlimbarIcon.CloseLarge, "Close", () => session.Choose(null)));
		SetColumn(right, 2);
		Children.Add(right);
	}

	private Button WorkspaceButton(GlimbarIcon icon, string label, string hint, Action click)
	{
		var button = Icon(icon, label, click);
		var text = new TextBlock { Text = Translate(label), Foreground = Theme.PrimaryTextBrush, FontSize = 13,
			VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0), Visibility = Visibility.Collapsed };
		var glyph = (UIElement)button.Content;
		var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 7, 0) };
		button.Content = group;
		group.Children.Add(glyph);
		group.Children.Add(text);
		button.Width = double.NaN;
		button.ToolTip = Translate(label) + " · " + Translate(hint);
		ToolTipService.SetShowOnDisabled(button, true);
		SizeChanged += (_, _) => text.Visibility = ActualWidth >= 1024 ? Visibility.Visible : Visibility.Collapsed;
		return button;
	}

	internal void RefreshWorkspace()
	{
		_restore.IsEnabled = _session.HasWorkspace;
		_restore.Opacity = _restore.IsEnabled ? 1 : 0.45;
	}

	private Button Icon(GlimbarIcon icon, string text, Action click)
	{
		var button = new Button { Content = _controls.CreateGlimbarIconShape(icon, 17, Theme.PrimaryTextBrush),
			ToolTip = Translate(text), Width = 32, Height = 32, Margin = new Thickness(2, 0, 2, 0),
			Cursor = Cursors.Hand, Template = _buttonTemplate };
		AutomationProperties.SetName(button, Translate(text));
		button.Click += (_, _) => click();
		return button;
	}

	internal void SetDesktops(IReadOnlyList<OverviewDesktop> desktops)
	{
		_editor = null;
		_strip.Children.Clear();
		CanMove = desktops.Count > 1;
		_add.Visibility = desktops.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
		_native.Width = desktops.Count == 0 ? double.NaN : 32;
		_native.Content = desktops.Count == 0
			? new TextBlock { Text = Translate("Windows task view"), Foreground = Theme.PrimaryTextBrush, Margin = new Thickness(12, 0, 12, 0) }
			: _controls.CreateGlimbarIconShape(GlimbarIcon.ExternalLink, 17, Theme.PrimaryTextBrush);
		foreach (var desktop in desktops)
		{
			var label = new TextBlock { Text = desktop.Name, MaxWidth = 155, TextTrimming = TextTrimming.CharacterEllipsis,
				FontSize = 14, FontWeight = FontWeights.Medium, Foreground = desktop.IsCurrent ? Theme.AccentTextBrush : Theme.PrimaryTextBrush,
				Margin = new Thickness(11, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
			var select = new Button { Content = label, ToolTip = desktop.Name, Height = 34,
				Template = _buttonTemplate, Cursor = Cursors.Hand };
			AutomationProperties.SetName(select, desktop.Name);
			select.Click += (_, _) =>
			{
				if (desktop.IsCurrent) _session.Choose(null);
				else _session.ChangeDesktop(s => s.Switch(desktop.Id), dismiss: true);
			};
			var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { select } };
			var edit = Icon(GlimbarIcon.Pencil, "Rename desktop", () => EditName(desktop, content, select));
			content.Children.Add(edit);
			if (CanMove)
				content.Children.Add(Icon(GlimbarIcon.X, "Remove desktop", () =>
					_session.ChangeDesktop(s => s.Remove(desktop.Id), dismiss: desktop.IsCurrent, refreshWindows: true)));
			var chip = new Border { Child = content, Tag = desktop, CornerRadius = new CornerRadius(13),
				Background = desktop.IsCurrent ? Theme.RowSelectedBackgroundBrush : Theme.RowSubtleBackgroundBrush,
				BorderBrush = desktop.IsCurrent ? Theme.AccentTextBrush : Theme.ControlBorderBrush,
				BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(4, 0, 4, 0) };
			chip.PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; EditName(desktop, content, select); };
			_strip.Children.Add(chip);
			if (desktop.IsCurrent && !IsLoaded) chip.Loaded += (_, _) => chip.BringIntoView();
		}
	}

	private void EditName(OverviewDesktop desktop, Panel panel, Button original)
	{
		if (_editor != null) return;
		var editor = _editor = _controls.CreateTextBox(desktop.Name, 158);
		editor.MaxLength = 100;
		AutomationProperties.SetName(editor, Translate("Rename desktop"));
		void Finish(bool save)
		{
			if (_editor != editor) return;
			_editor = null;
			panel.Children.Remove(editor);
			original.Visibility = Visibility.Visible;
			string name = editor.Text.Trim();
			if (save && name.Length > 0 && name != desktop.Name) _session.ChangeDesktop(s => s.Rename(desktop.Id, name));
		}
		editor.PreviewKeyDown += (_, e) =>
		{
			if (e.Key is not (Key.Escape or Key.Enter)) return;
			e.Handled = true;
			Finish(e.Key == Key.Enter);
		};
		editor.LostKeyboardFocus += (_, _) => Finish(false);
		original.Visibility = Visibility.Collapsed;
		panel.Children.Insert(0, editor);
		editor.Focus();
		editor.SelectAll();
	}

	internal Guid? DropTarget(Point? point)
	{
		if (point == null && _drop == null) return null;
		var viewport = new Rect(_scroll.TranslatePoint(default, this), _scroll.RenderSize);
		if (point is { } cursor && viewport.Contains(cursor) && _scroll.ScrollableWidth > 0)
		{
			if (cursor.X > viewport.Right - 20) _scroll.LineRight();
			else if (cursor.X < viewport.Left + 20) _scroll.LineLeft();
		}
		var target = point is { } p && viewport.Contains(p)
			? _strip.Children.OfType<Border>().FirstOrDefault(chip =>
			chip.Tag is OverviewDesktop { IsCurrent: false } && new Rect(chip.TranslatePoint(default, this), chip.RenderSize).Contains(p)) : null;
		if (_drop != target)
		{
			if (_drop != null) _drop.BorderBrush = Theme.ControlBorderBrush;
			_drop = target;
			if (_drop != null) _drop.BorderBrush = Theme.AccentTextBrush;
		}
		return (_drop?.Tag as OverviewDesktop)?.Id;
	}
}
