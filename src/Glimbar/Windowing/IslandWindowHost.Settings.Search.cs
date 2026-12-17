using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static CancellationTokenSource? _pendingSettingsSearch;

	private static void CancelSettingsSearch()
	{
		_pendingSettingsSearch?.Cancel();
		_pendingSettingsSearch = null;
		_settingsSearchResultGeneration++;
	}

	private static void RegisterSearchableSettingRow(SettingText setting, FrameworkElement row) =>
		RegisterSearchableSettingRow(setting.Title, setting.Description, setting.Note, row);

	private static void RegisterSearchableSettingRow(string title, string description, string note, FrameworkElement row)
	{
		string? pageId = _settingsSearchPageId;
		if (pageId != null && title.Length > 0)
		{
			_settingsSearchEntries.Add((pageId, GlimbarLocalization.Translate(title),
				CombineSettingDescription(GlimbarLocalization.Translate(description), GlimbarLocalization.Translate(note)), row));
		}
	}

	private static void RegisterSearchableSettingRow(string title, string description, FrameworkElement row)
	{
		string? pageId = _settingsSearchPageId;
		if (pageId != null && title.Length > 0)
		{
			_settingsSearchEntries.Add((pageId, GlimbarLocalization.Translate(title), (description.Length > 0) ? GlimbarLocalization.Translate(description) : "", row));
		}
	}

	private static void RebuildSearchableRows(StackPanel rows, FrameworkElement editor, Action populate)
	{
		// Only the current page's editor is indexed. A late completion from a closed page must stay unindexed.
		string? previous = _settingsSearchPageId;
		_settingsSearchEntries.RemoveAll(entry => entry.Row.IsDescendantOf(rows));
		_settingsSearchPageId = previous ?? _settingsSearchEntries.FirstOrDefault(entry => editor.IsDescendantOf(entry.Row)).Page;
		try
		{
			rows.Children.Clear();
			populate();
		}
		finally { _settingsSearchPageId = previous; }
	}

	private const int SearchResultLimit = 40;
	private const int SearchResultBatchSize = 8;
	private static int _settingsSearchResultGeneration;

	private sealed class SearchResultRenderState
	{
		public bool Complete { get; set; }
	}

	internal static (SearchEntry[] Rows, int Total) FindSettings(SearchEntry[] entries, string query, CancellationToken token)
	{
		var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		bool simple = CultureInfo.CurrentCulture.TwoLetterISOLanguageName is "en" or "zh" && terms.All(IsSimpleSearchText);
		var matches = new List<(SearchEntry Entry, int Score)>();
		foreach (var entry in entries)
		{
			if (token.IsCancellationRequested) return ([], 0);
			bool ordinal = simple && entry.SimpleText;
			int score = 0;
			bool matched = true;
			foreach (string term in terms)
			{
				if (MatchesSearchTerm(entry.Title, term, ordinal) || entry.Aliases != null && MatchesSearchTerm(entry.Aliases, term, ordinal))
				{
					score++;
					continue;
				}
				if (MatchesSearchTerm(entry.PageLabel, term, ordinal) || MatchesSearchTerm(entry.Description, term, ordinal)) continue;
				if (entry.HasCaptureNote && MatchesCaptureNote(term, ordinal)) continue;
				matched = false;
				break;
			}
			if (matched)
			{
				// Offer the editor before the widget picker for shared names such as Ping and Currency rates.
				if (entry.Title.Equals(query, StringComparison.OrdinalIgnoreCase) || IsExactAlias(entry.Aliases, query))
					score += terms.Length + 1;
				if (entry.WidgetTile) score--;
				matches.Add((entry, score));
			}
		}
		var rows = matches.OrderByDescending(match => match.Score).Take(SearchResultLimit).Select(match => match.Entry).ToArray();
		return (rows, matches.Count);
	}

	private static bool IsExactAlias(string? aliases, string query)
	{
		if (aliases == null) return false;
		foreach (var alias in aliases.AsSpan().EnumerateLines())
			if (alias.Equals(query, StringComparison.OrdinalIgnoreCase)) return true;
		return false;
	}

	private static bool MatchesCaptureNote(string term, bool ordinal)
	{
		bool enabled = MatchesSearchTerm(Labels.SurfaceCapture(true), term, ordinal);
		bool disabled = MatchesSearchTerm(Labels.SurfaceCapture(false), term, ordinal);
		return enabled == disabled ? enabled : WindowCaptureService.IsWindowCaptureEnabled() == enabled;
	}

	private static (FrameworkElement Box, TextBox Input) CreateSettingsSearchBox()
	{
		TextBox searchInput = new TextBox
		{
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0.0),
			Foreground = _primaryTextBrush,
			CaretBrush = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 13.0,
			SelectionBrush = _highlightBrush,
			SelectionTextBrush = _onAccentTextBrush,
			FocusVisualStyle = null,
			VerticalContentAlignment = VerticalAlignment.Center,
			Padding = new Thickness(0.0)
		};
		ApplyTextContextMenu(searchInput);
		TextBlock placeholder = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Search settings"),
			Foreground = _mutedTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 13.0,
			IsHitTestVisible = false,
			VerticalAlignment = VerticalAlignment.Center,
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		AutomationProperties.SetName(searchInput, placeholder.Text);
		searchInput.TextChanged += delegate
		{
			placeholder.Visibility = ((searchInput.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
		};
		FrameworkElement frameworkElement = CreateGlimbarIconMask(GlimbarIcon.Search, 15.0);
		frameworkElement.Margin = new Thickness(0.0, 0.0, 9.0, 0.0);
		frameworkElement.VerticalAlignment = VerticalAlignment.Center;
		Grid grid = new Grid();
		grid.Children.Add(placeholder);
		grid.Children.Add(searchInput);
		DockPanel dockPanel = new DockPanel();
		DockPanel.SetDock(frameworkElement, Dock.Left);
		dockPanel.Children.Add(frameworkElement);
		dockPanel.Children.Add(grid);
		Border searchBorder = new Border
		{
			Height = 34.0,
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0),
			Padding = new Thickness(11.0, 0.0, 11.0, 0.0),
			CornerRadius = new CornerRadius(17.0),
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			Background = _rowSubtleBackgroundBrush,
			Child = new ContentControl
			{
				Content = dockPanel,
				Foreground = _secondaryTextBrush,
				Focusable = false,
				IsTabStop = false
			},
			Cursor = Cursors.IBeam
		};
		searchBorder.MouseLeftButtonDown += delegate
		{
			searchInput.Focus();
		};
		searchInput.GotKeyboardFocus += delegate
		{
			searchBorder.BorderBrush = _rowBorderBrush;
		};
		searchInput.LostKeyboardFocus += delegate
		{
			searchBorder.BorderBrush = _controlBorderBrush;
		};
		return (Box: searchBorder, Input: searchInput);
	}

	private static StackPanel CreateSearchPanel(string title)
	{
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(36.0, 4.0, 36.0, 28.0)
		};
		StackPanel searchHeader = new StackPanel
		{
			Margin = new Thickness(0.0, 6.0, 0.0, 18.0)
		};
		searchHeader.Children.Add(new TextBlock
		{
			Text = GlimbarLocalization.Translate("Search").ToUpperInvariant(),
			Foreground = _mutedTextBrush,
			FontFamily = _monoFontFamily,
			FontSize = 10.5
		});
		searchHeader.Children.Add(new TextBlock
		{
			Text = title,
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 24.0,
			FontWeight = FontWeights.Bold,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
		});
		stackPanel.Children.Add(searchHeader);
		return stackPanel;
	}

	private static ControlTemplate CreateNavigationTemplate()
	{
		var template = CreateCompactButtonTemplate();
		template.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty, new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Background")));
		template.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusedProperty, new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Background")));
		return template;
	}

	private static StackPanel BuildSettingsSearchResults(string query, IReadOnlyList<SearchEntry> list, int total,
		Action<StackPanel, SearchEntry> onNavigate, SearchResultRenderState render)
	{
		var stackPanel = CreateSearchPanel(list.Count == 0
			? GlimbarLocalization.TranslateFormat("Nothing matches “{0}”", query)
			: total > list.Count ? GlimbarLocalization.TranslateFormat("First {0} of {1} settings for “{2}”", list.Count, total, query)
			: GlimbarLocalization.TranslateFormat("{0} for “{1}”", list.Count == 1
				? GlimbarLocalization.Translate("1 setting") : GlimbarLocalization.TranslateFormat("{0} settings", list.Count), query));
		if (list.Count == 0)
		{
			stackPanel.Children.Add(CreateTextBlock("Try another word: a feature (lyrics, clipboard), a thing it does (mute, hide), or a page's name.", _secondaryTextBrush, 12.5));
			render.Complete = true;
			return stackPanel;
		}
		StackPanel resultsPanel = new StackPanel();
		var template = CreateNavigationTemplate();
		resultsPanel.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, args) =>
		{
			if (args.OriginalSource is Button { Tag: SearchEntry resultEntry })
				onNavigate(stackPanel, resultEntry);
		}));
		void AddResult(SearchEntry resultEntry)
		{
			TextBlock titleLabel = CreateTextBlock(resultEntry.Title, _primaryTextBrush, 14.0, FontWeights.SemiBold);
			TextBlock pageLabel = new TextBlock
			{
				Text = resultEntry.PageLabel,
				Foreground = _mutedTextBrush,
				FontFamily = _monoFontFamily,
				FontSize = 10.5,
				Margin = new Thickness(0.0, 3.0, 0.0, 0.0)
			};
			string summary = resultEntry.Description;
			StackPanel resultContent = new StackPanel();
			resultContent.Children.Add(titleLabel);
			if (summary.Length > 0)
			{
				int end = summary.IndexOf('\n');
				TextBlock descriptionLabel = new TextBlock
				{
					Text = end >= 0 ? summary[..end] : summary,
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 12.0,
					TextTrimming = TextTrimming.CharacterEllipsis,
					Margin = new Thickness(0.0, 3.0, 0.0, 0.0)
				};
				resultContent.Children.Add(descriptionLabel);
			}
			resultContent.Children.Add(pageLabel);
			Button resultButton = new Button
			{
				Content = resultContent,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				Padding = new Thickness(12.0, 10.0, 12.0, 10.0),
				Background = Brushes.Transparent,
				Foreground = _primaryTextBrush,
				BorderThickness = new Thickness(0.0),
				Cursor = Cursors.Hand,
				Template = template
			};
			AutomationProperties.SetName(resultButton, $"{resultEntry.Title} · {resultEntry.PageLabel}");
			resultButton.Tag = resultEntry;
			if (summary.Length > 0)
			{
				AutomationProperties.SetHelpText(resultButton, summary);
				resultButton.ToolTip = summary;
			}
			resultsPanel.Children.Add(resultButton);
			resultsPanel.Children.Add(new Border
			{
				Height = 1.0,
				Background = _rowSelectedBackgroundBrush,
				Margin = new Thickness(12.0, 0.0, 12.0, 0.0)
			});
		}
		stackPanel.Children.Add(new Border
		{
			BorderBrush = _rowSelectedBackgroundBrush,
			BorderThickness = new Thickness(0.0, 1.0, 0.0, 0.0),
			Child = resultsPanel
		});
		int generation = ++_settingsSearchResultGeneration;
		int next = 0;
		void AppendBatch()
		{
			if (generation != _settingsSearchResultGeneration) return;
			int end = Math.Min(next + SearchResultBatchSize, list.Count);
			for (; next < end; next++)
				AddResult(list[next]);
			if (next == list.Count)
			{
				render.Complete = true;
				return;
			}
			resultsPanel.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(AppendBatch));
		}
		AppendBatch();
		return stackPanel;
	}

	private sealed partial class GeneralSettingsPage
	{
		private void ScrollToSetting(FrameworkElement element)
		{
			_content.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (_settingsScrollViewer != _content || _content.Content is not Visual ancestor || !element.IsDescendantOf(ancestor)) return;
				double top = element.TransformToAncestor(ancestor).Transform(new Point()).Y;
				_content.ScrollToVerticalOffset(Math.Max(0, top - 80));
				if (element is not Panel panel) return;
				// Repeated jumps must not restore a previous highlight as the original brush.
				_clearHighlight?.Invoke();
				var original = panel.Background;
				panel.Background = _rowHoverBackgroundBrush;
				var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
				_clearHighlight = () =>
				{
					StopFeedbackTimer(timer);
					panel.Background = original;
					_clearHighlight = null;
				};
				timer.Tick += (_, _) => _clearHighlight?.Invoke();
				StartFeedbackTimer(timer);
			});
		}
	}

	// ASCII and ordinary Han labels have no combining or ignorable characters. Other scripts,
	// user-provided names with accents/formatting, and other system locales keep linguistic matching.
	private static bool IsSimpleSearchText(string text)
	{
		foreach (char c in text)
		{
			if (c is >= ' ' and <= '~' or '\n' or '\r' or >= '\u4e00' and <= '\u9fff'
				or 'é' or '…' or '、' or '。' or '，' or '：' or '；' or '？' or '（' or '）' or '“' or '”' or '「' or '」') continue;
			return false;
		}
		return true;
	}

	private static bool MatchesSearchTerm(string text, string term, bool ordinal) =>
		text.Contains(term, StringComparison.OrdinalIgnoreCase)
		|| !ordinal && text.Contains(term, StringComparison.CurrentCultureIgnoreCase);
}
