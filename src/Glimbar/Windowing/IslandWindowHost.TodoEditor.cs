using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void ShowTodoEditor(AppSettings settings, Func<IReadOnlyList<TodoItem>> getTodos,
		Action<Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>>> updateTodos) =>
		_todoEditorService.ShowTodoEditor(settings, getTodos, updateTodos);
}
