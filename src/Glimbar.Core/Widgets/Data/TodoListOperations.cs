using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class TodoListOperations
{
	public const int MaxItems = 30;
	private const int MaxTextLength = 200;

	public static IReadOnlyList<TodoItem> AddWithNewId(IReadOnlyList<TodoItem> list, string text) =>
		AddTodo(list, text, CreateTodoId());

	public static string CreateTodoId() => Guid.NewGuid().ToString("n")[..8];

	public static IReadOnlyList<TodoItem> AddTodo(IReadOnlyList<TodoItem> list, string text, string todoId)
	{
		if (list.Any(item => item.Id == todoId))
		{
			return list;
		}
		string title = text.Trim();
		if (title.Length == 0)
		{
			return list;
		}
		if (list.Count >= MaxItems)
		{
			TodoItem? completed = list.FirstOrDefault(item => item.Done);
			if (completed is null)
			{
				return list;
			}
			list = Remove(list, completed.Id);
		}
		if (title.Length > MaxTextLength)
		{
			title = title[..MaxTextLength];
		}
		return Array.AsReadOnly<TodoItem>([.. list, new TodoItem(todoId, title)]);
	}

	public static IReadOnlyList<TodoItem> ToggleDone(IReadOnlyList<TodoItem> list, string todoId)
	{
		if (!list.Any(item => item.Id == todoId))
		{
			return list;
		}
		return list.Select(item => item.Id == todoId ? item with { Done = !item.Done } : item)
			.ToList().AsReadOnly();
	}

	public static IReadOnlyList<TodoItem> Remove(IReadOnlyList<TodoItem> list, string todoId) =>
		list.Where(item => item.Id != todoId).ToList().AsReadOnly();

	public static IReadOnlyList<TodoItem> GetOpen(IReadOnlyList<TodoItem> list) =>
		list.Where(item => !item.Done).ToList().AsReadOnly();

	public static IReadOnlyList<TodoItem> SortDoneLast(IReadOnlyList<TodoItem> list) =>
		list.Where(item => !item.Done).Concat(list.Where(item => item.Done)).ToList().AsReadOnly();
}
