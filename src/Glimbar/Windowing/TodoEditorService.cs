using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal sealed class TodoEditorService
{
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private Window? _todoEditorWindow;

	internal TodoEditorService(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
		WindowIconService icons, WindowControlFactory controls)
	{
		_uiThread = uiThread;
		_theme = theme;
		_chrome = chrome;
		_icons = icons;
		_controls = controls;
	}

	internal void ShowTodoEditor(AppSettings settings, Func<IReadOnlyList<TodoItem>> getTodos,
		Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateTodos)
	{
		_uiThread.GetDispatcher().BeginInvoke(() =>
		{
			_theme.ApplyThemeSettings(settings);
			if (_todoEditorWindow is not { IsVisible: true })
				_todoEditorWindow = CreateTodoEditorWindow(getTodos, updateTodos);
			UiThreadService.ActivateWindow(_todoEditorWindow);
		});
	}

	internal Window CreateTodoEditorWindow(Func<IReadOnlyList<TodoItem>> getTodos, Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateTodos)
	{
		var items = new StackPanel();
		var todoEditor = new TodoListEditor
		{
			Owner = this,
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
				Foreground = _theme.AccentTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 17.0,
				FontWeight = FontWeights.SemiBold,
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(8.0, 0.0, 0.0, 0.0)
			},
			NewTodoInput = _controls.CreateTextBox("", 0.0),
			TextPlaceholder = new TextBlock
			{
				Text = GlimbarLocalization.Translate("Something to do…"),
				Foreground = _theme.SecondaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 15.0,
				Margin = new Thickness(15.0, 0.0, 0.0, 0.0),
				VerticalAlignment = VerticalAlignment.Center,
				IsHitTestVisible = false
			},
			StatusLabel = new TextBlock
			{
				Foreground = _theme.SecondaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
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
				Icon = _icons.GetApplicationIcon()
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
			if (ReferenceEquals(_todoEditorWindow, todoEditor.EditorWindow)) _todoEditorWindow = null;
		};
		Button addButton = _controls.CreateTextButton("Add", () => todoEditor.TryAddTodo());
		addButton.Background = _theme.AccentBrush;
		addButton.Foreground = _theme.OnAccentTextBrush;
		addButton.FontWeight = FontWeights.SemiBold;
		addButton.Template = _theme.CreateTourButtonTemplate();
		addButton.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		Button doneButton = _controls.CreateTextButton("Done", todoEditor.CloseEditor);
		doneButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		doneButton.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
		Button clearDoneButton = _controls.CreateTextButton("Clear done", todoEditor.ClearCompletedTodos);
		clearDoneButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		Border element = new Border
		{
			Width = 34.0,
			Height = 34.0,
			CornerRadius = new CornerRadius(17.0),
			Background = _theme.AccentBrush,
			Margin = new Thickness(0.0, 0.0, 12.0, 0.0),
			Child = _controls.CreateGlimbarIconShape(GlimbarIcon.ListChecks, 16.0, _theme.OnAccentTextBrush, true)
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
					Foreground = _theme.PrimaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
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
		_chrome.ConfigureDialogWindow(todoEditor.EditorWindow, stackPanel, 20.0, false, true);
		todoEditor.EditorWindow.SourceInitialized += todoEditor.OnSourceInitialized;
		todoEditor.EditorWindow.Loaded += todoEditor.OnEditorLoaded;
		return todoEditor.EditorWindow;
	}

	private FrameworkElement BuildTodoItemRow(TodoItem item, Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateItems)
	{
		Button toggleButton = CreateTodoActionButton(GlimbarIcon.Check, item.Done, item.Done ? GlimbarLocalization.Translate("Mark as not done") : GlimbarLocalization.Translate("Mark as done"), () =>
		{
			updateItems((IReadOnlyList<TodoItem> readOnlyList) => TodoListOperations.ToggleDone(readOnlyList, item.Id));
		});
		if (item.Done)
		{
			toggleButton.Background = _theme.AccentBrush;
			toggleButton.Foreground = _theme.OnAccentTextBrush;
		}
		Button removeButton = CreateTodoActionButton(GlimbarIcon.Trash, false, GlimbarLocalization.Translate("Remove"), () =>
		{
			updateItems((IReadOnlyList<TodoItem> readOnlyList) => TodoListOperations.Remove(readOnlyList, item.Id));
		});
		removeButton.Foreground = _theme.SecondaryTextBrush;
		TextBlock element = new TextBlock
		{
			Text = item.Text,
			Foreground = (item.Done ? _theme.SecondaryTextBrush : _theme.PrimaryTextBrush),
			FontFamily = _theme.BodyFontFamily,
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

	private Button CreateTodoActionButton(GlimbarIcon icon, bool filled, string tooltip, Action onClick)
	{
		Button button = new Button
		{
			Content = _icons.CreateGlimbarIconMask(icon, 14.0, filled),
			Width = 30.0,
			Height = 30.0,
			Padding = new Thickness(0.0),
			Background = Brushes.Transparent,
			Foreground = _theme.PrimaryTextBrush,
			BorderThickness = new Thickness(0.0),
			Cursor = Cursors.Hand,
			Template = _theme.CreateCardButtonTemplate(),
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

	private sealed class TodoListEditor
	{
		internal required TodoEditorService Owner;
		public required IReadOnlyList<TodoItem> Todos;
		public required Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> UpdateTodos;
		public required StackPanel TodoRowsPanel;
		public required TextBlock OpenCountLabel;
		public required WheelScrollViewer TodoScrollViewer;
		public required TextBox NewTodoInput;
		public required Window EditorWindow;
		public required TextBlock StatusLabel;
		public required TextBlock TextPlaceholder;
		public required Func<IReadOnlyList<TodoItem>> GetTodos;

		internal void ApplyTodoChanges(Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>> updateTodos)
		{
			Todos = updateTodos(Todos);
			UpdateTodos(updateTodos);
			RebuildTodoRows();
		}

		internal void RebuildTodoRows()
		{
			TodoRowsPanel.Children.Clear();
			foreach (TodoItem item in TodoListOperations.SortDoneLast(Todos))
			{
				TodoRowsPanel.Children.Add(Owner.BuildTodoItemRow(item, ApplyTodoChanges));
			}
			int openCount = Todos.Count(todo => !todo.Done);
			OpenCountLabel.Text = openCount > 0 ? openCount.ToString() : "";
			TodoScrollViewer.Visibility = Todos.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		internal bool TryAddTodo()
		{
			string todoText = NewTodoInput.Text.Trim();
			if (todoText.Length == 0) return false;
			string todoId = TodoListOperations.CreateTodoId();
			ApplyTodoChanges(todos => TodoListOperations.AddTodo(todos, todoText, todoId));
			// A completed item can make room without changing the list size.
			if (Todos.Any(item => item.Id == todoId))
			{
				NewTodoInput.Clear();
				StatusLabel.Text = GlimbarLocalization.Translate("Added. Another, or Done.");
				return true;
			}
			StatusLabel.Text = GlimbarLocalization.Translate("The list is full. Clear done items to make room.");
			return false;
		}

		internal void OnTodoTextChanged(object sender, TextChangedEventArgs e)
		{
			TextPlaceholder.Visibility = ((NewTodoInput.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void OnTodoKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				e.Handled = true;
				TryAddTodo();
			}
		}

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				EditorWindow.Close();
			}
		}

		internal void OnWindowActivated(object? _, EventArgs e)
		{
			Todos = GetTodos();
			RebuildTodoRows();
		}

		internal void CloseEditor()
		{
			if (string.IsNullOrWhiteSpace(NewTodoInput.Text) || TryAddTodo())
				EditorWindow.Close();
		}

		internal void ClearCompletedTodos()
		{
			ApplyTodoChanges(TodoListOperations.GetOpen);
			StatusLabel.Text = GlimbarLocalization.Translate("Done items cleared.");
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			Owner._chrome.TryDragWindow(EditorWindow);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			Owner._icons.ApplyProcessWindowIcons(EditorWindow);
		}

		internal void OnEditorLoaded(object sender, RoutedEventArgs e)
		{
			NewTodoInput.Focus();
		}
	}
}
