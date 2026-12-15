using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandWindowHostAppRulesTests
{
	[Theory]
	[InlineData("zh-Hans", "未保存", "已移除，尚未保存")]
	[InlineData("en", "Not saved", "Removed, not saved")]
	public void RuleBadgesFollowEditsRemovalAndUndo(string language, string edited, string removed) => OnSta(() =>
	{
		var original = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			var editor = new RulesView(new AppRule("reader", AppBehaviour.Normal));
			editor.Select(0, AppBehaviour.Slim);
			Assert.Equal(edited, editor.VisibleBadge);
			editor.Remove(0);
			Assert.Equal(removed, editor.VisibleBadge);
			editor.Undo();
			Assert.Null(editor.VisibleBadge);
			Assert.False(editor.CanSave);
		}
		finally { GlimbarLocalization.SetLanguage(original); }
	});

	[Fact]
	public void RebuildingTheEditorLeavesThePreviousViewAttachedToItsOwnControls() => OnSta(() =>
	{
		var commits = new List<IReadOnlyList<AppRule>>();
		var editor = new IslandWindowHost.AppRuleEditor { RunningAppsRequested = true, CommitRules = commits.Add };
		var first = IslandWindowHost.BuildAppRulesView(editor, [new AppRule("first", AppBehaviour.Normal)], _ => { });
		var oldRows = editor.RuleRowsPanel;
		var oldSave = editor.SaveButton;
		var oldStatus = editor.RuleStatusLabel;
		var second = IslandWindowHost.BuildAppRulesView(editor, [], _ => { });

		Assert.NotSame(first, second);
		Assert.NotSame(oldRows, editor.RuleRowsPanel);
		Assert.NotSame(oldSave, editor.SaveButton);
		Assert.NotSame(oldStatus, editor.RuleStatusLabel);
		Assert.Single(oldRows.Children);
		Assert.Empty(editor.RuleRowsPanel.Children);
		Assert.Empty(editor.DraftRules);
		Assert.False(editor.SaveButton.IsEnabled);
		Assert.Empty(commits);
	});

	[Theory]
	[InlineData(0, AppBehaviour.Game)]
	[InlineData(1, AppBehaviour.Hide)]
	[InlineData(2, AppBehaviour.Normal)]
	public void ChangingBehaviourSavesOnlyTheSelectedRow(int index, AppBehaviour behaviour) => OnSta(() =>
	{
		AppRule[] original = [new("first", AppBehaviour.Normal), new("middle", AppBehaviour.Slim), new("last", AppBehaviour.Game)];
		var editor = new RulesView(original);
		var expected = original.ToArray();
		var previous = original[index].Behaviour;
		expected[index] = original[index] with { Behaviour = behaviour };

		editor.Select(index, behaviour);
		Assert.Equal(expected, editor.Draft);
		Assert.Equal(previous, original[index].Behaviour);
		Assert.Empty(editor.Commits);
		editor.Save();
		Assert.Equal(expected, Assert.Single(editor.Commits));
		Assert.True(editor.Option(index, behaviour).IsChecked);
	});

	[Fact]
	public void AddingAnAppDefaultsToHideAndRejectsCaseDuplicatesBeforeAndAfterSaving() => OnSta(() =>
	{
		var editor = new RulesView(new AppRule("", AppBehaviour.Normal));
		Assert.Empty(editor.Draft);
		editor.Add("Player");
		Assert.Equal(new AppRule("Player", AppBehaviour.Hide), Assert.Single(editor.Draft));
		Assert.True(editor.Option(0, AppBehaviour.Hide).IsChecked);
		editor.Add("PLAYER");
		Assert.Single(editor.Draft);
		Assert.Equal(Visibility.Visible, editor.Status.Visibility);
		editor.Select(0, AppBehaviour.Slim);
		Assert.Equal(Visibility.Collapsed, editor.Status.Visibility);
		editor.Save();
		Assert.Equal(new AppRule("Player", AppBehaviour.Slim), Assert.Single(Assert.Single(editor.Commits)));
		editor.Add("player");
		Assert.Single(editor.Draft);
		Assert.False(editor.CanSave);
	});

	[Fact]
	public void ChoosingTheOriginalBehaviourAgainClearsTheEdit() => OnSta(() =>
	{
		var editor = new RulesView(new AppRule("reader", AppBehaviour.Normal));
		editor.Select(0, AppBehaviour.Game);
		Assert.True(editor.CanSave);
		editor.Select(0, AppBehaviour.Normal);
		Assert.False(editor.CanSave);
		Assert.Equal(AppBehaviour.Normal, Assert.Single(editor.Draft).Behaviour);
		Assert.Empty(editor.Commits);
	});

	[Fact]
	public void RemovingANewRuleLeavesNoUndoRowAndIgnoresAStaleSelection() => OnSta(() =>
	{
		var existing = new AppRule("reader", AppBehaviour.Normal);
		var editor = new RulesView(existing);
		editor.Add("temporary");
		Assert.Equal(new[] { existing, new AppRule("temporary", AppBehaviour.Hide) }, editor.Draft);
		var staleOption = editor.Option(1, AppBehaviour.Slim);
		editor.Remove(1);
		Assert.Single(editor.Rows);
		staleOption.IsChecked = true;
		Assert.Equal(existing, Assert.Single(editor.Draft));
		Assert.False(editor.CanSave);
		Assert.Empty(editor.Commits);
	});

	[Fact]
	public void UndoRestoresTheMiddleRowAndRemovalReindexesTheRemainingOptions() => OnSta(() =>
	{
		var first = new AppRule("first", AppBehaviour.Game);
		var middle = new AppRule("middle", AppBehaviour.Slim);
		var last = new AppRule("last", AppBehaviour.Hide);
		var editor = new RulesView(first, middle, last);
		editor.Remove(1);
		Assert.Equal(new[] { first, last }, editor.Draft);
		Assert.True(editor.CanSave);
		editor.Undo();
		Assert.Equal(new[] { first, middle, last }, editor.Draft);
		Assert.False(editor.CanSave);

		editor.Remove(1);
		editor.Select(1, AppBehaviour.Normal);
		editor.Save();
		Assert.Equal(new[] { first, new AppRule("last", AppBehaviour.Normal) }, Assert.Single(editor.Commits));
		Assert.Equal(2, editor.Rows.Count);
	});

	[Fact]
	public void ReaddingARemovedAppRestoresItsRuleOnlyUntilDeletionIsSaved() => OnSta(() =>
	{
		var saved = new AppRule("Reader", AppBehaviour.Game);
		var editor = new RulesView(saved);
		editor.Remove(0);
		editor.Add("READER");
		Assert.Equal(saved, Assert.Single(editor.Draft));
		Assert.False(editor.CanSave);
		editor.Remove(0);
		editor.Save();
		Assert.Empty(Assert.Single(editor.Commits));
		Assert.Empty(editor.Rows);
		editor.Add("reader");
		Assert.Equal(new AppRule("reader", AppBehaviour.Hide), Assert.Single(editor.Draft));
		Assert.True(editor.CanSave);
	});

	private sealed class RulesView
	{
		private readonly IslandWindowHost.AppRuleEditor _editor;
		private readonly Button _add;
		private string _selectedProcess = "";

		public RulesView(params AppRule[] rules)
		{
			// Use the production controls without enumerating running processes or displaying the picker.
			_editor = new IslandWindowHost.AppRuleEditor { RunningAppsRequested = true, CommitRules = Commits.Add };
			var view = IslandWindowHost.BuildAppRulesView(_editor, rules, selected => selected(_selectedProcess));
			_add = ButtonNamed(view, "Add rule");
			Assert.False(CanSave);
		}

		public List<IReadOnlyList<AppRule>> Commits { get; } = [];
		public IReadOnlyList<AppRule> Draft => _editor.DraftRules;
		public UIElementCollection Rows => _editor.RuleRowsPanel.Children;
		public TextBlock Status => _editor.RuleStatusLabel;
		public bool CanSave => _editor.SaveButton.IsEnabled;
		public string? VisibleBadge => Find<Border>(_editor.RuleRowsPanel)
			.SingleOrDefault(border => border.Visibility == Visibility.Visible && border.Child is TextBlock)?.Child is TextBlock label
				? label.Text : null;

		public void Add(string process)
		{
			_selectedProcess = process;
			Click(_add);
		}

		public ToggleButton Option(int row, AppBehaviour behaviour) =>
			Find<ToggleButton>(Rows[row]).Single(button => Equals(button.Tag, behaviour.ToString()));

		public void Select(int row, AppBehaviour behaviour) => Option(row, behaviour).IsChecked = true;
		public void Remove(int row) => Click(ButtonNamed(Rows[row], "✕"));
		public void Undo() => Click(ButtonNamed(_editor.RuleRowsPanel, "Undo"));

		public void Save()
		{
			Assert.True(CanSave);
			// A settings page built on a different STA may still be waiting for its render acknowledgement.
			// Our in-memory save completes synchronously. Leave other pages' pending callbacks alone.
			const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
			var rendered = Assert.IsAssignableFrom<FieldInfo>(typeof(IslandWindowHost).GetField("_renderedSettingsVersion", flags));
			var latest = Assert.IsAssignableFrom<FieldInfo>(typeof(IslandWindowHost).GetField("_latestSettingsVersion", flags));
			var previous = rendered.GetValue(null);
			try
			{
				rendered.SetValue(null, latest.GetValue(null));
				Click(_editor.SaveButton);
			}
			finally
			{
				rendered.SetValue(null, previous);
			}
			Assert.False(CanSave);
			Assert.Same(Commits[^1], _editor.SavedRules);
		}

		private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		private static Button ButtonNamed(DependencyObject root, string label) =>
			Find<Button>(root).Single(button => Equals(button.Content, GlimbarLocalization.Translate(label)));

		private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
		{
			foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
			{
				if (child is T match)
					yield return match;
				foreach (var descendant in Find<T>(child))
					yield return descendant;
			}
		}
	}

	private static void OnSta(Action test)
	{
		ExceptionDispatchInfo? failure = null;
		var thread = new Thread(() =>
		{
			try { test(); }
			catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
			finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
		})
		{ IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "App rule editing timed out on the UI thread.");
		failure?.Throw();
	}
}
