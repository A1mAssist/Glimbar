using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Widgets.Data;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class TodoListEditor
	{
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
				TodoRowsPanel.Children.Add(BuildTodoItemRow(item, ApplyTodoChanges));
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
			TryDragWindow(EditorWindow);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(EditorWindow);
		}

		internal void OnEditorLoaded(object sender, RoutedEventArgs e)
		{
			NewTodoInput.Focus();
		}
	}
}
