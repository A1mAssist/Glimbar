using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void ToggleTodoCompletion(int displayedIndex)
	{
		var displayed = TodoListOperations.SortDoneLast(_settings.Todos);
		if (displayedIndex < 0 || displayedIndex >= displayed.Count) return;

		// The list can be reordered before the queued edit runs.
		string todoId = displayed[displayedIndex].Id;
		MutateTodoList(todos => TodoListOperations.ToggleDone(todos, todoId));
	}

	private void ShowTodoListEditor()
	{
		WindowServices.TodoEditor.ShowTodoEditor(_settings, () => _settings.Todos, MutateTodoList);
	}

	private void MutateTodoList(Func<IReadOnlyList<TodoItem>, IReadOnlyList<TodoItem>> mutate)
	{
		_pendingSettingsUpdates.Enqueue(current => current with { Todos = mutate(current.Todos) });
		InvalidateIsland();
	}

	private void ShowNoteEditor()
	{
		WindowServices.TextEditor.ShowMultilineTextEditor(_settings, () => _settings.NoteText, (string noteText) =>
		{
			_pendingSettingsUpdates.Enqueue(current => current with { NoteText = noteText });
			InvalidateWidgetTileCache(WidgetTiles.Note);
			InvalidateIsland();
		});
	}

	private void ShowDesktopWidgetLabelEditor(string? widgetName)
	{
		WindowServices.TextEditor.ShowSingleLineTextEditor(_settings, () => GetDesktopWidgetLabel(widgetName), text =>
		{
			string label = LabelTextNormalizer.Normalize(text);
			_pendingSettingsUpdates.Enqueue(current => current with
			{
				TextWidgetText = label,
				DesktopWidgets = widgetName is null ? current.DesktopWidgets : current.DesktopWidgets
					.Select(widget => widget.Tile == widgetName ? widget with { Text = label } : widget)
					.ToList().AsReadOnly()
			});
			InvalidateIsland();
		});
	}

	private string GetDesktopWidgetLabel(string? widgetName)
	{
		var widget = widgetName is null ? null : _settings.DesktopWidgets.FirstOrDefault(item => item.Tile == widgetName);
		return LabelTextNormalizer.NormalizeOrFallback(widget?.Text, _settings.TextWidgetText);
	}

	private void ShowCalculatorEditor()
	{
		WindowServices.Calculator.Show(_settings, _settings.CalcLine,
			(from, to) => _currencyRateService.Snapshot.GetExchangeRate(from, to), SaveCalculation);
	}

	private void SaveCalculation(string expression, string result)
	{
		_pendingSettingsUpdates.Enqueue(current => current with { CalcLine = expression, CalcAnswer = result });
		InvalidateWidgetTileCache(WidgetTiles.Calculator);
		InvalidateIsland();
	}

	private void OpenSiteStatus(int index)
	{
		var sites = _websiteWidgetService.GetSiteStatuses();
		if (index < 0 || index >= sites.Count) return;
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(sites[index].Site.ToString())
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Website widget: open: " + exception.Message);
		}
	}

	private void OpenPhotoFolder()
	{
		string? photoPath = _photoFolderLoader?.CurrentPhotoPath;
		if (photoPath == null)
		{
			OpenSettingsSection("Widgets", "Widgets");
			return;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(photoPath)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Photos: open: " + exception.Message);
		}
	}
}
