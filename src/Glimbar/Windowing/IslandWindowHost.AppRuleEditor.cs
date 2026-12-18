using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class AppRuleEditor
	{
		public IReadOnlyList<AppRule> DraftRules = [];
		public IReadOnlyList<AppRule> SavedRules = [];
		public TextBlock RuleStatusLabel = CreateTextBlock("", _accentTextBrush, 12.0, FontWeights.SemiBold);
		public Button SaveButton = CreateSaveButton("Save");
		public required Action<IReadOnlyList<AppRule>> CommitRules;
		public StackPanel RuleRowsPanel = new();
		public bool RunningAppsRequested;

		internal bool HasPendingRules() => DraftRules.Count != SavedRules.Count || DraftRules.Any(IsUnsavedRule);

		internal bool IsUnsavedRule(AppRule rule) => !SavedRules.Contains(rule);

		internal void SetStatusMessage(string message)
		{
			RuleStatusLabel.Text = message;
			RuleStatusLabel.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		internal void UpdateSaveButton() => SetSaveButtonEnabled(SaveButton, HasPendingRules());

		internal void SetDraftRules(IReadOnlyList<AppRule> draft, bool rebuildRows = true)
		{
			DraftRules = draft;
			SetStatusMessage("");
			if (rebuildRows)
				RebuildRuleRows();
			UpdateSaveButton();
		}

		internal void SaveRules()
		{
			if (!HasPendingRules())
				return;

			// The draft can change while the saved version waits for a render acknowledgement.
			var submitted = DraftRules;
			var previous = SavedRules;
			RunButtonActionWithTimeout(SaveButton, () => CommitRules(submitted), ConfirmSave, HasPendingRules);

			void ConfirmSave()
			{
				SavedRules = submitted;
				SetStatusMessage("✓ " + DescribeRuleChanges(previous, submitted,
					process => _runningAppService.ResolveRunningApp(process, _runningAppService.CachedApps).Name));
				RebuildRuleRows();
			}
		}

		internal void OnSaveRulesClick(object sender, RoutedEventArgs e) => SaveRules();

		internal void RebuildRuleRows()
		{
			RuleRowsPanel.Children.Clear();
			var runningApps = _runningAppService.CachedApps;
			if (!RunningAppsRequested && (DraftRules.Count > 0 || SavedRules.Count > 0))
			{
				RunningAppsRequested = true;
				RunOnDispatcherAsync(RuleRowsPanel.Dispatcher, _runningAppService.GetRunningAppsForPicker, OnRunningAppsLoaded, "Running apps");
			}

			for (int index = 0; index < DraftRules.Count; index++)
				RuleRowsPanel.Children.Add(BuildRuleRow(DraftRules[index], index, runningApps));
			foreach (AppRule removed in SavedRules.Where(IsRemovedRule))
				RuleRowsPanel.Children.Add(BuildRemovedRuleRow(removed, runningApps));
		}

		internal void OnRunningAppsLoaded(IReadOnlyList<ProcessRunningApp> runningApps)
		{
			bool changed = !_runningAppService.HasCachedApps || !runningApps.SequenceEqual(_runningAppService.CachedApps);
			_runningAppService.SetRunningApps(runningApps);
			if (changed)
				RebuildRuleRows();
		}

		internal bool IsRemovedRule(AppRule savedRule) => !DraftRules.Any(rule => IsSameAppRule(rule, savedRule));

		internal StackPanel BuildRuleRow(AppRule rule, int index, IReadOnlyList<ProcessRunningApp> runningApps)
		{
			var grid = CreateSettingRowGrid();
			var (name, icon) = _runningAppService.ResolveRunningApp(rule.Process, runningApps);
			var badge = CreateBadge("Not saved");
			badge.Visibility = IsUnsavedRule(rule) ? Visibility.Visible : Visibility.Collapsed;
			grid.Children.Add(BuildAppRuleRow(name, rule.Process, icon, badge, false));

			var description = CreateTextBlock(GetBehaviourDescription(rule.Behaviour), _secondaryTextBrush, 11.5);
			description.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			var options = BuildOptionButtons(_appBehaviourOptions, rule.Behaviour.ToString(), ChangeBehaviour, 460.0);
			options.HorizontalAlignment = HorizontalAlignment.Left;
			var controls = new StackPanel
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
				Children = { options, description }
			};
			Grid.SetRow(controls, 1);
			Grid.SetColumnSpan(controls, 2);
			grid.Children.Add(controls);
			var remove = CreateTextButton("✕", () => SetDraftRules(DraftRules.Where((_, position) => position != index).ToArray()));
			remove.ToolTip = GlimbarLocalization.Translate("Remove this rule");
			grid.Children.Add(AlignSaveButton(remove));
			return AddRowSeparator(grid);

			void ChangeBehaviour(string value)
			{
				rule = rule with { Behaviour = Enum.Parse<AppBehaviour>(value) };
				description.Text = GlimbarLocalization.Translate(GetBehaviourDescription(rule.Behaviour));
				badge.Visibility = IsUnsavedRule(rule) ? Visibility.Visible : Visibility.Collapsed;
				SetDraftRules(ReplaceRule(DraftRules, index, rule), rebuildRows: false);
			}
		}

		internal StackPanel BuildRemovedRuleRow(AppRule removed, IReadOnlyList<ProcessRunningApp> runningApps)
		{
			var grid = CreateSettingRowGrid();
			var (name, icon) = _runningAppService.ResolveRunningApp(removed.Process, runningApps);
			var row = BuildAppRuleRow(name, removed.Process, icon, CreateBadge("Removed, not saved"), true);
			row.Opacity = 0.6;
			grid.Children.Add(row);
			var undo = CreateTextButton("Undo", () =>
			{
				int index = Math.Min(SavedRules.ToList().IndexOf(removed), DraftRules.Count);
				var draft = new List<AppRule>(DraftRules);
				draft.Insert(Math.Max(0, index), removed);
				SetDraftRules(draft.AsReadOnly());
			});
			undo.ToolTip = GlimbarLocalization.Translate("Keep this rule");
			grid.Children.Add(AlignSaveButton(undo));
			return AddRowSeparator(grid);
		}

		internal void AddRuleForProcess(string process)
		{
			bool MatchesProcess(AppRule rule) => string.Equals(rule.Process, process, StringComparison.OrdinalIgnoreCase);
			if (DraftRules.Any(MatchesProcess))
			{
				SetStatusMessage(GlimbarLocalization.TranslateFormat("{0} has a rule already: change it above.", _runningAppService.GetRunningAppName(process)));
				return;
			}
			var added = SavedRules.FirstOrDefault(MatchesProcess) ?? new AppRule(process, AppBehaviour.Hide);
			SetDraftRules(Array.AsReadOnly<AppRule>([.. DraftRules, added]));
		}
	}
}
