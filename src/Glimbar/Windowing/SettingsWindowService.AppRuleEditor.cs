using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public sealed class AppRuleEditor
	{
		private readonly SettingsWindowService _owner;
		public IReadOnlyList<AppRule> DraftRules = [];
		public IReadOnlyList<AppRule> SavedRules = [];
		public TextBlock RuleStatusLabel;
		public Button SaveButton;
		public required Action<IReadOnlyList<AppRule>> CommitRules;
		public StackPanel RuleRowsPanel = new();
		public bool RunningAppsRequested;

		internal AppRuleEditor(SettingsWindowService owner)
		{
			_owner = owner;
			RuleStatusLabel = owner.CreateTextBlock("", owner._accentTextBrush, 12.0, FontWeights.SemiBold);
			SaveButton = owner.CreateSaveButton("Save");
		}

		internal bool HasPendingRules() => DraftRules.Count != SavedRules.Count || DraftRules.Any(IsUnsavedRule);

		internal bool IsUnsavedRule(AppRule rule) => !SavedRules.Contains(rule);

		internal void SetStatusMessage(string message)
		{
			RuleStatusLabel.Text = message;
			RuleStatusLabel.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		internal void UpdateSaveButton() => _owner.SetSaveButtonEnabled(SaveButton, HasPendingRules());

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
			_owner.RunButtonActionWithTimeout(SaveButton, () => CommitRules(submitted), ConfirmSave, HasPendingRules);

			void ConfirmSave()
			{
				SavedRules = submitted;
				SetStatusMessage("✓ " + _owner.DescribeRuleChanges(previous, submitted,
					process => _owner._runningAppService.ResolveRunningApp(process, _owner._runningAppService.CachedApps).Name));
				RebuildRuleRows();
			}
		}

		internal void OnSaveRulesClick(object sender, RoutedEventArgs e) => SaveRules();

		internal void RebuildRuleRows()
		{
			RuleRowsPanel.Children.Clear();
			var runningApps = _owner._runningAppService.CachedApps;
			if (!RunningAppsRequested && (DraftRules.Count > 0 || SavedRules.Count > 0))
			{
				RunningAppsRequested = true;
				_owner.RunOnDispatcherAsync(RuleRowsPanel.Dispatcher, _owner._runningAppService.GetRunningAppsForPicker, OnRunningAppsLoaded, "Running apps");
			}

			for (int index = 0; index < DraftRules.Count; index++)
				RuleRowsPanel.Children.Add(BuildRuleRow(DraftRules[index], index, runningApps));
			foreach (AppRule removed in SavedRules.Where(IsRemovedRule))
				RuleRowsPanel.Children.Add(BuildRemovedRuleRow(removed, runningApps));
		}

		internal void OnRunningAppsLoaded(IReadOnlyList<ProcessRunningApp> runningApps)
		{
			bool changed = !_owner._runningAppService.HasCachedApps || !runningApps.SequenceEqual(_owner._runningAppService.CachedApps);
			_owner._runningAppService.SetRunningApps(runningApps);
			if (changed)
				RebuildRuleRows();
		}

		internal bool IsRemovedRule(AppRule savedRule) => !DraftRules.Any(rule => _owner.IsSameAppRule(rule, savedRule));

		internal StackPanel BuildRuleRow(AppRule rule, int index, IReadOnlyList<ProcessRunningApp> runningApps)
		{
			var grid = _owner.CreateSettingRowGrid();
			string displayId = SettingsWindowService.GetAppRuleDisplayId(rule);
			var (name, icon) = _owner._runningAppService.ResolveRunningApp(displayId, runningApps);
			var badge = _owner.CreateBadge("Not saved");
			badge.Visibility = IsUnsavedRule(rule) ? Visibility.Visible : Visibility.Collapsed;
			grid.Children.Add(_owner.BuildAppRuleRow(name, displayId, icon, badge, false));

			var description = _owner.CreateTextBlock(_owner.GetBehaviourDescription(rule.Behaviour), _owner._secondaryTextBrush, 11.5);
			description.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			var options = _owner.BuildOptionButtons(_owner._appBehaviourOptions, rule.Behaviour.ToString(), ChangeBehaviour, 460.0);
			options.HorizontalAlignment = HorizontalAlignment.Left;
			var advanced = new StackPanel
			{
				Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
				Visibility = HasMatchDetails(rule) ? Visibility.Visible : Visibility.Collapsed
			};
			var detailsButton = _owner.CreateTextButton(
				advanced.Visibility == Visibility.Visible ? "Hide details" : "Match details", () => { });
			detailsButton.Click += (_, _) =>
			{
				bool show = advanced.Visibility != Visibility.Visible;
				advanced.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
				detailsButton.Content = GlimbarLocalization.Translate(show ? "Hide details" : "Match details");
			};
			detailsButton.HorizontalAlignment = HorizontalAlignment.Left;
			detailsButton.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			void AddMatchField(string label, string value, Func<AppRule, string, AppRule> apply)
			{
				var line = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Margin = new Thickness(0.0, 4.0, 0.0, 0.0)
				};
				TextBlock caption = _owner.CreateTextBlock(GlimbarLocalization.Translate(label), _owner._secondaryTextBrush, 11.5);
				caption.Width = 112.0;
				caption.VerticalAlignment = VerticalAlignment.Center;
				TextBox box = _owner.CreateTextBox(value ?? "", 300.0);
				box.TextChanged += (_, _) =>
				{
					rule = apply(rule, box.Text.Trim());
					badge.Visibility = IsUnsavedRule(rule) ? Visibility.Visible : Visibility.Collapsed;
					SetDraftRules(_owner.ReplaceRule(DraftRules, index, rule), rebuildRows: false);
				};
				line.Children.Add(caption);
				line.Children.Add(box);
				advanced.Children.Add(line);
			}
			AddMatchField("Executable path", rule.ExecutablePath, (value, text) => value with { ExecutablePath = text });
			AddMatchField("Publisher", rule.Publisher, (value, text) => value with { Publisher = text });
			AddMatchField("Window class", rule.WindowClass, (value, text) => value with { WindowClass = text });
			AddMatchField("Monitor ID", rule.MonitorId, (value, text) => value with { MonitorId = text });
			var controls = new StackPanel
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
				Children = { options, description, detailsButton, advanced }
			};
			Grid.SetRow(controls, 1);
			Grid.SetColumnSpan(controls, 2);
			grid.Children.Add(controls);
			var remove = _owner.CreateTextButton("✕", () => SetDraftRules(DraftRules.Where((_, position) => position != index).ToArray()));
			remove.ToolTip = GlimbarLocalization.Translate("Remove this rule");
			grid.Children.Add(_owner.AlignSaveButton(remove));
			return _owner.AddRowSeparator(grid);

			void ChangeBehaviour(string value)
			{
				rule = rule with { Behaviour = Enum.Parse<AppBehaviour>(value) };
				description.Text = GlimbarLocalization.Translate(_owner.GetBehaviourDescription(rule.Behaviour));
				badge.Visibility = IsUnsavedRule(rule) ? Visibility.Visible : Visibility.Collapsed;
				SetDraftRules(_owner.ReplaceRule(DraftRules, index, rule), rebuildRows: false);
			}

			static bool HasMatchDetails(AppRule value) =>
				!string.IsNullOrWhiteSpace(value.ExecutablePath) || !string.IsNullOrWhiteSpace(value.Publisher)
				|| !string.IsNullOrWhiteSpace(value.WindowClass) || !string.IsNullOrWhiteSpace(value.MonitorId);
		}

		internal StackPanel BuildRemovedRuleRow(AppRule removed, IReadOnlyList<ProcessRunningApp> runningApps)
		{
			var grid = _owner.CreateSettingRowGrid();
			string displayId = SettingsWindowService.GetAppRuleDisplayId(removed);
			var (name, icon) = _owner._runningAppService.ResolveRunningApp(displayId, runningApps);
			var row = _owner.BuildAppRuleRow(name, displayId, icon, _owner.CreateBadge("Removed, not saved"), true);
			row.Opacity = 0.6;
			grid.Children.Add(row);
			var undo = _owner.CreateTextButton("Undo", () =>
			{
				int index = Math.Min(SavedRules.ToList().IndexOf(removed), DraftRules.Count);
				var draft = new List<AppRule>(DraftRules);
				draft.Insert(Math.Max(0, index), removed);
				SetDraftRules(draft.AsReadOnly());
			});
			undo.ToolTip = GlimbarLocalization.Translate("Keep this rule");
			grid.Children.Add(_owner.AlignSaveButton(undo));
			return _owner.AddRowSeparator(grid);
		}

		internal void AddRuleForProcess(string process)
		{
			var candidate = new AppRule(process, AppBehaviour.Hide);
			if (DraftRules.Any(rule => _owner.IsSameAppRule(rule, candidate))
				|| SavedRules.Any(rule => _owner.IsSameAppRule(rule, candidate)))
			{
				SetStatusMessage(GlimbarLocalization.TranslateFormat("{0} has a rule already: change it above.", _owner._runningAppService.GetRunningAppName(process)));
				return;
			}
			SetDraftRules(Array.AsReadOnly<AppRule>([.. DraftRules, candidate]));
		}
	}
}
