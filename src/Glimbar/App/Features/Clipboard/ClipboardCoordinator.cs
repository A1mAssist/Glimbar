using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Clipboard;

internal sealed class ClipboardCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IReadOnlyList<IslandWindow> _windows;
	private readonly float _hudSeconds;
	private readonly Action _invalidateIsland;
	private readonly Action<Action> _postToMainThread;
	private readonly HudCoordinator _hud;
	private readonly NotificationCoordinator _notifications;
	private readonly SettingsWindowService _settingsWindow;
	// Built after clipboard because it reads clipboard history; clipboard is wired at runtime.
	private PhoneShareCoordinator _phoneShare = null!;

	private readonly ClipboardHistoryStore _store = new();
	private readonly ConcurrentQueue<string> _incomingTexts = new();
	private IReadOnlyList<ClipboardEntry> _entries = Array.Empty<ClipboardEntry>();
	private bool _panelSnapshotSubscribed;
	private int _panelSnapshotStale = 1;
	private float _scroll;
	private string? _copiedText;
	private double _feedbackUntil;
	private ClipFilter _filter;
	private ScreenColor _screenColour;
	private double _nextPruneAt;

	internal ClipboardCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		IReadOnlyList<IslandWindow> windows,
		float hudSeconds,
		Action invalidateIsland,
		Action<Action> postToMainThread,
		HudCoordinator hud,
		NotificationCoordinator notifications,
		SettingsWindowService settingsWindow)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_windows = windows;
		_hudSeconds = hudSeconds;
		_invalidateIsland = invalidateIsland;
		_postToMainThread = postToMainThread;
		_hud = hud;
		_notifications = notifications;
		_settingsWindow = settingsWindow;
	}

	internal void AttachCollaborators(PhoneShareCoordinator phoneShare) => _phoneShare = phoneShare;

	internal IReadOnlyList<ClipboardEntry> Entries => _entries;

	internal IReadOnlyList<ClipboardEntry> HistoryEntries => _store.Entries;

	internal string? CurrentEntryKey => _store.CurrentEntryKey;

	internal float ScrollOffset => _scroll;

	internal ClipFilter Filter => _filter;

	internal ScreenColor ScreenColour => _screenColour;

	internal string? CopiedText(double nowSeconds) => nowSeconds < _feedbackUntil ? _copiedText : null;

	internal void AttachWindow(IslandWindow window)
	{
		_store.SetCaptureEnabled(_settingsStore.Current.ClipboardEnabled);
		_store.AttachWindow(window.Overlay, _postToMainThread);
		_store.HistoryChanged += _invalidateIsland;
		_store.HistoryChanged += _phoneShare.RefreshClipboard;
		_store.ItemCopied += () =>
		{
			_scroll = 0f;
		};
		_store.ItemCopied += HandleClipboardCopied;
		_store.RetentionPeriod = TimeSpan.FromHours(Math.Clamp(_settingsStore.Current.ClipboardKeepHours, 1, 720));
		_store.HistorySize = Math.Clamp(_settingsStore.Current.ClipboardHistorySize, 3, 50);
		_store.Load();
	}

	internal void ApplySettings(AppSettings settings)
	{
		_store.HistorySize = Math.Clamp(settings.ClipboardHistorySize, 3, 50);
		_store.RetentionPeriod = TimeSpan.FromHours(Math.Clamp(settings.ClipboardKeepHours, 1, 720));
		_store.SetCaptureEnabled(settings.ClipboardEnabled);
	}

	internal void Tick(double nowSeconds)
	{
		if (nowSeconds >= _nextPruneAt)
		{
			_nextPruneAt = nowSeconds + 60;
			_store.PruneHistory();
		}
	}

	internal bool TickFeedback(double nowSeconds)
	{
		if (_copiedText == null)
			return false;
		if (nowSeconds < _feedbackUntil + 0.05)
			return true;
		_copiedText = null;
		return false;
	}

	internal void EnsurePanelSnapshot()
	{
		if (!_panelSnapshotSubscribed)
		{
			_panelSnapshotSubscribed = true;
			_store.HistoryChanged += MarkPanelSnapshotStale;
		}
		var source = _store.Entries;
		bool stale = Interlocked.Exchange(ref _panelSnapshotStale, 0) != 0;
		if (stale || _entries.Count != source.Count)
			_entries = SnapshotItems(source, _entries);
	}

	private void MarkPanelSnapshotStale() => Volatile.Write(ref _panelSnapshotStale, 1);

	private static IReadOnlyList<T> SnapshotItems<T>(IReadOnlyList<T> current, IReadOnlyList<T> previous) where T : class
	{
		if (current.Count != previous.Count)
			return [.. current];
		for (int index = 0; index < current.Count; index++)
			if (!ReferenceEquals(current[index], previous[index]))
				return [.. current];
		return previous;
	}

	internal bool Scroll(IslandWindow window, float delta)
	{
		if (window.Renderer.ClipboardScrollUnitCount > window.Renderer.VisibleClipboardUnits)
		{
			_scroll = Math.Clamp(_scroll + delta, 0f, window.Renderer.ClipboardScrollUnitCount - window.Renderer.VisibleClipboardUnits);
			return true;
		}
		return false;
	}

	internal void EnqueueIncomingText(string text) => _incomingTexts.Enqueue(text);

	internal void DrainIncomingTexts()
	{
		while (_incomingTexts.TryDequeue(out var text))
		{
			if (!_store.TryCopyText(text)) continue;
			string preview = text.Length > 60 ? IslandRenderer.PreviewPrefix(text, 60) + "…" : text;
			_notifications.Show(GlimbarLocalization.Translate("From your phone"),
				GlimbarLocalization.TranslateFormat("On the clipboard: {0}", preview), null, 0f, NoticeGlyph.Phone);
		}
	}

	internal void HandleClick(Hit hit)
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
				_store.ClearUnpinned();
				break;
			case IslandHit.ClipboardFilter:
				_filter = (ClipFilter)hit.Index;
				_scroll = 0f;
				break;
			case IslandHit.ClipboardLayout:
				_scroll = 0f;
				_settingsStore.QueueEdit(settings => settings with { ClipboardList = !settings.ClipboardList });
				break;
			case IslandHit.SnippetItem:
				if (hit.Index < _settingsStore.Current.Snippets.Count)
					CopyClipboardText(_settingsStore.Current.Snippets[hit.Index].Text, 1.2);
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
				string text = _store.Entries[index].Text;
				_feedbackUntil = 0;
				_store.CopyEntry(index, copied =>
				{
					if (copied)
						ShowClipboardFeedback(text, 1.2);
					else
						_notifications.Show(GlimbarLocalization.Translate("Could not copy"),
							GlimbarLocalization.Translate("Couldn't copy this item. Try again."), null, 0f, NoticeGlyph.Warning);
				});
				break;
			case IslandHit.ClipboardRemove:
				_store.RemoveEntry(index);
				break;
			case IslandHit.ClipboardPin:
				_store.TogglePin(index);
				break;
		}
	}

	private int MapClipboardIndex(int index)
	{
		return FindReferenceIndex(_entries, index, _store.Entries);
	}

	private static int FindReferenceIndex<TItem>(IReadOnlyList<TItem> previous, int index, IReadOnlyList<TItem> current) where TItem : class
	{
		if (index < 0 || index >= previous.Count)
		{
			return -1;
		}
		TItem previousItem = previous[index];
		for (int currentIndex = 0; currentIndex < current.Count; currentIndex++)
		{
			if (current[currentIndex] == previousItem)
			{
				return currentIndex;
			}
		}
		return -1;
	}

	private ClipboardEntry? GetClipboardEntry(int index)
	{
		if (index < 0 || index >= _entries.Count)
		{
			return null;
		}
		return _entries[index];
	}

	private void RemoveSnippet(int index)
	{
		if (index < _settingsStore.Current.Snippets.Count)
			UpdateSnippets(snippets => snippets.Where((_, position) => position != index).ToArray());
	}

	private void ToggleSnippet(string text)
	{
		UpdateSnippets((IReadOnlyList<Snippet> readOnlyList) =>
		{
			if (readOnlyList.Any((Snippet matchingSnippet) => matchingSnippet.Text == text))
			{
				return readOnlyList.Where((Snippet remainingSnippet) => remainingSnippet.Text != text).ToArray();
			}
			int writeIndex = 0;
			Snippet[] array = new Snippet[1 + readOnlyList.Count];
			foreach (Snippet readOnly in readOnlyList)
			{
				array[writeIndex] = readOnly;
				writeIndex++;
			}
			array[writeIndex] = new Snippet(ClipboardCaptureFilter.BuildSnippetLabel(text), text);
			return array;
		});
	}

	private void UpdateSnippets(Func<IReadOnlyList<Snippet>, IReadOnlyList<Snippet>> update)
	{
		_settingsStore.QueueEdit((AppSettings appSettings) =>
		{
			IReadOnlyList<Snippet> readOnlyList = update(appSettings.Snippets);
			_settingsWindow.RefreshClipboardSnippets(readOnlyList);
			return appSettings with { Snippets = readOnlyList };
		});
		_invalidateIsland();
	}

	private void CopyTextFromImage(string path)
	{
		_ = Task.Run(async () =>
		{
			string? text = await ClipboardHistoryStore.OcrImageAsync(path);
			_postToMainThread(() =>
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
		if (_store.TryCopyText(text))
			ShowClipboardFeedback(text, feedbackSeconds);
	}

	private void ShowClipboardFeedback(string text, double seconds)
	{
		_copiedText = text;
		_feedbackUntil = _uptimeStopwatch.Elapsed.TotalSeconds + seconds;
	}

	internal void PickScreenColour()
	{
		ScreenColor? sampledColor = ScreenPixelSampler.GetColorAtCursor();
		if (!sampledColor.HasValue)
		{
			_notifications.Show(GlimbarLocalization.Translate("Colour"), GlimbarLocalization.Translate("That spot could not be read."), null, 0f, NoticeGlyph.Colour);
			return;
		}
		ScreenColor copiedColor = (_screenColour = sampledColor.GetValueOrDefault());
		_store.TryCopyText(copiedColor.Hex);
		_hud.Show(HudKind.Color, _hudSeconds + 1f, "");
	}

	private void HandleClipboardCopied()
	{
		_postToMainThread(() =>
		{
			if (_settingsStore.Current.ClipboardCopiedPeek && !_windows.Any((IslandWindow islandWindow) => islandWindow.PanelController.Mode == IslandMode.Expanded))
			{
				_hud.Show(HudKind.Copied, 1.2f, GlimbarLocalization.Translate("Copied"));
			}
		});
	}

	internal void SetFilter(ClipFilter filter) => _filter = filter;

	internal void SeedTexts(params string[] texts) => _store.SeedTexts(texts);

	internal void SeedImage(string imagePath, int width, int height) => _store.SeedImage(imagePath, width, height);

	internal void SeedFiles(params string[] paths) => _store.SeedFiles(paths);

	internal void ClearAll() => _store.ClearAll();

	public void Dispose() => _store.Dispose();
}
