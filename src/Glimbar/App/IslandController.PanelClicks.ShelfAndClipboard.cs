using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Integrations;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleShelfClick(IslandWindow window, Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ShelfItem:
			case IslandHit.ShelfRemove:
				int index = MapShelfIndex(hit.Index);
				if (index < 0)
					return;
				if (hit.Kind == IslandHit.ShelfItem)
					SelectShelfItem(index);
				else
					_shelfService.RemoveAt(index);
				break;
			case IslandHit.ShelfClear:
				if (_shelfSelection.Active)
					_shelfService.RemovePaths(_shelfSelection.Paths);
				else
					_shelfService.Clear();
				break;
			case IslandHit.ShelfSelect:
				_shelfSelection = _shelfSelection.Active ? _shelfSelection.Clear() : _shelfSelection.Activate();
				break;
			case IslandHit.ShelfSelectAll:
				string[] paths = GetShelfPaths();
				_shelfSelection = _shelfSelection.ContainsAll(paths) ? _shelfSelection.ClearPaths() : _shelfSelection.WithPaths(paths);
				break;
			case IslandHit.ShelfShare:
				_shareSheetService.ShowShareSheet(_shelfSelection.Active
					? GetShelfPaths().Where(_shelfSelection.Contains).ToArray()
					: GetShelfPaths());
				break;
			case IslandHit.ShelfToPhone:
			case IslandHit.ShelfFromPhone:
				_phoneShare.Open(window, hit.Kind == IslandHit.ShelfFromPhone, _uptimeStopwatch.Elapsed.TotalSeconds);
				break;
		}
	}

	private void HandleClipboardClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.ClipboardItem:
			case IslandHit.ClipboardRemove:
			case IslandHit.ClipboardPin:
				HandleClipboardEntryClick(hit);
				break;
			case IslandHit.ClipboardText:
				if (GetClipboardEntry(hit.Index)?.PicturePath is { } path)
					CopyTextFromImage(path);
				break;
			case IslandHit.ClipboardSnippet:
				if (GetClipboardEntry(hit.Index) is { } entry)
					ToggleSnippet(entry.Text);
				break;
			case IslandHit.ClipboardClear:
				_clipboardHistoryStore.ClearUnpinned();
				break;
			case IslandHit.ClipboardFilter:
				_clipFilter = (ClipFilter)hit.Index;
				_clipboardScroll = 0f;
				break;
			case IslandHit.ClipboardLayout:
				_clipboardScroll = 0f;
				_pendingSettingsUpdates.Enqueue(settings => settings with { ClipboardList = !settings.ClipboardList });
				break;
			case IslandHit.SnippetItem:
				if (hit.Index < _settings.Snippets.Count)
					CopyClipboardText(_settings.Snippets[hit.Index].Text, 1.2);
				break;
			case IslandHit.SnippetRemove:
				RemoveSnippet(hit.Index);
				break;
		}
	}

	private void HandleClipboardEntryClick(Hit hit)
	{
		// History can change between drawing the row and receiving the click.
		int index = MapClipboardIndex(hit.Index);
		if (index < 0)
			return;

		switch (hit.Kind)
		{
			case IslandHit.ClipboardItem:
				string text = _clipboardHistoryStore.Entries[index].Text;
				_clipboardFeedbackUntil = 0;
				_clipboardHistoryStore.CopyEntry(index, copied =>
				{
					if (copied)
						ShowClipboardFeedback(text, 1.2);
					else
						_notifications.Show(GlimbarLocalization.Translate("Could not copy"),
							GlimbarLocalization.Translate("Couldn't copy this item. Try again."), glyph: NoticeGlyph.Warning);
				});
				break;
			case IslandHit.ClipboardRemove:
				_clipboardHistoryStore.RemoveEntry(index);
				break;
			case IslandHit.ClipboardPin:
				_clipboardHistoryStore.TogglePin(index);
				break;
		}
	}

	private void RemoveSnippet(int index)
	{
		if (index < _settings.Snippets.Count)
			UpdateSnippets(snippets => snippets.Where((_, position) => position != index).ToArray());
	}

	private void CopyTextFromImage(string path)
	{
		_ = Task.Run(async () =>
		{
			string? text = await ClipboardHistoryStore.OcrImageAsync(path);
			PostToMainThread(() =>
			{
				if (text is null)
					_notifications.Show(GlimbarLocalization.Translate("No text found"),
						GlimbarLocalization.Translate("Windows found no words in that picture."), null, 0f, NoticeGlyph.None);
				else
					CopyClipboardText(text, 2.4);
			});
		});
	}

	private void CopyClipboardText(string text, double feedbackSeconds)
	{
		if (_clipboardHistoryStore.TryCopyText(text))
			ShowClipboardFeedback(text, feedbackSeconds);
	}

	private void ShowClipboardFeedback(string text, double seconds)
	{
		_copiedClipboardText = text;
		_clipboardFeedbackUntil = _uptimeStopwatch.Elapsed.TotalSeconds + seconds;
	}
}
