using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void ShowTodoEditor(AppSettings settings, Func<IReadOnlyList<TodoItem>> getTodos,
		Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateTodos)
	{
		GetUiDispatcher().BeginInvoke(() =>
		{
			ApplyThemeSettings(settings);
			if (_todoEditorWindow is not { IsVisible: true })
				_todoEditorWindow = CreateTodoEditorWindow(getTodos, updateTodos);
			ActivateWindow(_todoEditorWindow);
		});
	}

	internal static Window CreateTodoEditorWindow(Func<IReadOnlyList<TodoItem>> getTodos, Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateTodos)
	{
		var items = new StackPanel();
		var todoEditor = new TodoListEditor
		{
			UpdateTodos = updateTodos,
			GetTodos = getTodos,
			Todos = getTodos(),
			TodoRowsPanel = items,
			TodoScrollViewer = new WheelScrollViewer
			{
				Content = items,
				MaxHeight = 320.0,
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Margin = new Thickness(0.0, 0.0, 0.0, 14.0)
			},
			OpenCountLabel = new TextBlock
			{
				Foreground = _accentTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 17.0,
				FontWeight = FontWeights.SemiBold,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(8.0, 0.0, 0.0, 0.0)
			},
			NewTodoInput = CreateTextBox("", 0.0),
			TextPlaceholder = new TextBlock
			{
				Text = GlimbarLocalization.Translate("Something to do…"),
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 15.0,
				Margin = new Thickness(15.0, 0.0, 0.0, 0.0),
				VerticalAlignment = VerticalAlignment.Center,
				IsHitTestVisible = false
			},
			StatusLabel = new TextBlock
			{
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 11.5,
				Margin = new Thickness(2.0, 8.0, 0.0, 0.0),
				Text = GlimbarLocalization.Translate("Enter adds it. Add a few in a row.")
			},
			EditorWindow = new Window
			{
				Title = GlimbarLocalization.Translate("To do"),
				Width = 420.0,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = GetApplicationIcon()
			}
		};
		todoEditor.NewTodoInput.Width = double.NaN;
		todoEditor.NewTodoInput.MaxLength = 200;
		todoEditor.NewTodoInput.HorizontalAlignment = HorizontalAlignment.Stretch;
		todoEditor.NewTodoInput.FontSize = 15.0;
		todoEditor.NewTodoInput.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		Grid grid = new Grid();
		grid.Children.Add(todoEditor.NewTodoInput);
		grid.Children.Add(todoEditor.TextPlaceholder);
		todoEditor.NewTodoInput.TextChanged += todoEditor.OnTodoTextChanged;
		todoEditor.NewTodoInput.KeyDown += todoEditor.OnTodoKeyDown;
		todoEditor.EditorWindow.KeyDown += todoEditor.OnWindowKeyDown;
		todoEditor.EditorWindow.Activated += todoEditor.OnWindowActivated;
		todoEditor.EditorWindow.Closed += (_, _) =>
		{
			if (_todoEditorWindow == todoEditor.EditorWindow) _todoEditorWindow = null;
		};
		Button addButton = CreateTextButton("Add", () => todoEditor.TryAddTodo());
		addButton.Background = _accentBrush;
		addButton.Foreground = _onAccentTextBrush;
		addButton.FontWeight = FontWeights.SemiBold;
		addButton.Template = CreateTourButtonTemplate();
		addButton.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		Button doneButton = CreateTextButton("Done", todoEditor.CloseEditor);
		doneButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		doneButton.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		Button clearDoneButton = CreateTextButton("Clear done", todoEditor.ClearCompletedTodos);
		clearDoneButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		Border element = new Border
		{
			Width = 34.0,
			Height = 34.0,
			CornerRadius = new CornerRadius(17.0),
			Background = _accentBrush,
			Margin = new Thickness(0.0, 0.0, 12.0, 0.0),
			Child = new TextBlock
			{
				Text = "",
				FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
				FontSize = 16.0,
				Foreground = _onAccentTextBrush,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			}
		};
		DockPanel header = new DockPanel
		{
			Margin = new Thickness(0.0, 0.0, 0.0, 14.0),
			Background = Brushes.Transparent
		};
		DockPanel.SetDock(element, Dock.Left);
		header.Children.Add(element);
		header.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Children =
			{
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("To do"),
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 17.0,
					FontWeight = FontWeights.SemiBold,
					VerticalAlignment = VerticalAlignment.Center,
					Padding = new Thickness(1.0, 0.0, 0.0, 0.0)
				},
				todoEditor.OpenCountLabel
			}
		});
		header.MouseLeftButtonDown += todoEditor.OnTitleMouseDown;
		DockPanel actionPanel = new DockPanel
		{
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
			LastChildFill = false
		};
		DockPanel.SetDock(clearDoneButton, Dock.Left);
		DockPanel.SetDock(addButton, Dock.Right);
		DockPanel.SetDock(doneButton, Dock.Right);
		actionPanel.Children.Add(clearDoneButton);
		actionPanel.Children.Add(addButton);
		actionPanel.Children.Add(doneButton);
		todoEditor.RebuildTodoRows();
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				header,
				todoEditor.TodoScrollViewer,
				grid,
				todoEditor.StatusLabel,
				actionPanel
			}
		};
		ConfigureDialogWindow(todoEditor.EditorWindow, stackPanel, 20.0, false, true);
		todoEditor.EditorWindow.SourceInitialized += todoEditor.OnSourceInitialized;
		todoEditor.EditorWindow.Loaded += todoEditor.OnEditorLoaded;
		return todoEditor.EditorWindow;
	}

	private static FrameworkElement BuildTodoItemRow(TodoItem item, Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateItems)
	{
		Button toggleButton = CreateTodoActionButton(item.Done ? "" : "", item.Done ? GlimbarLocalization.Translate("Mark as not done") : GlimbarLocalization.Translate("Mark as done"), () =>
		{
			updateItems((IReadOnlyList<TodoItem> readOnlyList) => TodoListOperations.ToggleDone(readOnlyList, item.Id));
		});
		if (item.Done)
		{
			toggleButton.Background = _accentBrush;
			toggleButton.Foreground = _onAccentTextBrush;
		}
		Button removeButton = CreateTodoActionButton("", GlimbarLocalization.Translate("Remove"), () =>
		{
			updateItems((IReadOnlyList<TodoItem> readOnlyList) => TodoListOperations.Remove(readOnlyList, item.Id));
		});
		removeButton.Foreground = _secondaryTextBrush;
		TextBlock element = new TextBlock
		{
			Text = item.Text,
			Foreground = (item.Done ? _secondaryTextBrush : _primaryTextBrush),
			FontFamily = _bodyFontFamily,
			FontSize = 14.0,
			TextWrapping = TextWrapping.Wrap,
			TextDecorations = (item.Done ? TextDecorations.Strikethrough : null),
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(10.0, 0.0, 8.0, 0.0)
		};
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0)
		};
		DockPanel.SetDock(toggleButton, Dock.Left);
		DockPanel.SetDock(removeButton, Dock.Right);
		dockPanel.Children.Add(toggleButton);
		dockPanel.Children.Add(removeButton);
		dockPanel.Children.Add(element);
		return dockPanel;
	}

	private static Button CreateTodoActionButton(string label, string tooltip, Action onClick)
	{
		Button button = new Button
		{
			Content = label,
			Width = 30.0,
			Height = 30.0,
			Padding = new Thickness(0.0),
			Background = Brushes.Transparent,
			Foreground = _primaryTextBrush,
			BorderThickness = new Thickness(0.0),
			FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
			FontSize = 13.0,
			Cursor = Cursors.Hand,
			Template = CreateCardButtonTemplate(),
			VerticalAlignment = VerticalAlignment.Center,
			ToolTip = tooltip
		};
		AutomationProperties.SetName(button, tooltip);
		button.Click += delegate
		{
			onClick();
		};
		return button;
	}
}
