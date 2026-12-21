using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Scene;
using Image = System.Windows.Controls.Image;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private UIElement BuildAppRulesEditor(Func<IReadOnlyList<AppRule>> readRules, Action<IReadOnlyList<AppRule>> saveRules)
	{
		var editor = new AppRuleEditor(this) { CommitRules = saveRules };
		var view = BuildAppRulesView(editor, readRules(), _applicationPickerService.ShowRunningAppPicker);
		RegisterDeferredAction(editor.SaveRules);
		return view;
	}

	internal UIElement BuildAppRulesView(AppRuleEditor rulesEditor, IReadOnlyList<AppRule> rules, Action<Action<string>> pickApp)
	{
		// A rebuilt view must not reparent controls still attached to its predecessor.
		if (rulesEditor.RuleRowsPanel.Parent is not null)
		{
			rulesEditor.SaveButton.Click -= rulesEditor.OnSaveRulesClick;
			rulesEditor.RuleRowsPanel = new StackPanel();
			rulesEditor.RuleStatusLabel = CreateTextBlock("", _accentTextBrush, 12.0, FontWeights.SemiBold);
			rulesEditor.SaveButton = CreateSaveButton("Save");
		}
		rulesEditor.SavedRules = rules.Where(HasAppRuleTarget).ToArray();
		rulesEditor.DraftRules = rulesEditor.SavedRules;
		rulesEditor.RuleStatusLabel.Margin = new Thickness(16.0, 0.0, 16.0, 12.0);
		rulesEditor.RuleStatusLabel.Visibility = Visibility.Collapsed;
		rulesEditor.SaveButton.Click += rulesEditor.OnSaveRulesClick;
		TextBlock textBlock = CreateTextBlock("Pick an app and what the island does while it is in front, then press Save.", _secondaryTextBrush, 11.5);
		Button addRule = CreateTextButton("Add rule", () => pickApp(process =>
		{
			var candidate = new AppRule(process, AppBehaviour.Hide);
			if (rulesEditor.DraftRules.Any(rule => IsSameAppRule(rule, candidate))
				|| rulesEditor.SavedRules.Any(rule => IsSameAppRule(rule, candidate)))
			{
				rulesEditor.SetStatusMessage(GlimbarLocalization.TranslateFormat("{0} has a rule already: change it above.", _runningAppService.GetRunningAppName(process)));
				return;
			}
			var added = candidate;
			rulesEditor.SetDraftRules(Array.AsReadOnly<AppRule>([.. rulesEditor.DraftRules, added]));
		}));
		rulesEditor.SaveButton.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Children =
			{
				addRule,
				rulesEditor.SaveButton
			}
		};
		rulesEditor.RebuildRuleRows();
		return new Border
		{
			Background = _rowHoverBackgroundBrush,
			CornerRadius = new CornerRadius(10.0),
			Child = new StackPanel
			{
				Children =
				{
					rulesEditor.RuleRowsPanel,
					BuildSettingRowLayout(textBlock, stackPanel),
					rulesEditor.RuleStatusLabel
				}
			}
		};
	}

	private StackPanel BuildAppRuleRow(string appId, string displayName, ImageSource? icon, UIElement control, bool enabled)
	{
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 12.0, 0.0),
			Children = { (UIElement)((icon == null) ? CreateGlimbarIconMask(GlimbarIcon.AppWindow, 18.0) : new Image
			{
				Source = icon,
				Width = 20.0,
				Height = 20.0
			}) }
		};
		StackPanel appDetails = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(10.0, 0.0, 0.0, 0.0)
		};
		TextBlock textBlock = CreateTextBlock(appId, _primaryTextBrush, 13.0, FontWeights.SemiBold);
		textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
		textBlock.TextWrapping = TextWrapping.NoWrap;
		if (enabled)
		{
			textBlock.TextDecorations = TextDecorations.Strikethrough;
		}
		appDetails.Children.Add(textBlock);
		if (!string.Equals(appId, displayName, StringComparison.OrdinalIgnoreCase))
		{
			appDetails.Children.Add(CreateTextBlock(displayName, _secondaryTextBrush, 11.0));
		}
		stackPanel.Children.Add(appDetails);
		stackPanel.Children.Add(control);
		return stackPanel;
	}

	internal static bool HasAppRuleTarget(AppRule rule) =>
		!string.IsNullOrWhiteSpace(rule.Process) || !string.IsNullOrWhiteSpace(rule.ExecutablePath)
		|| !string.IsNullOrWhiteSpace(rule.Publisher) || !string.IsNullOrWhiteSpace(rule.WindowClass)
		|| !string.IsNullOrWhiteSpace(rule.MonitorId);

	internal static string GetAppRuleDisplayId(AppRule rule) =>
		!string.IsNullOrWhiteSpace(rule.Process)
			? rule.Process
			: Path.GetFileNameWithoutExtension(rule.ExecutablePath ?? "");

	internal bool IsSameAppRule(AppRule left, AppRule right)
	{
		return string.Equals(left.Process ?? "", right.Process ?? "", StringComparison.OrdinalIgnoreCase)
			&& string.Equals(left.ExecutablePath ?? "", right.ExecutablePath ?? "", StringComparison.OrdinalIgnoreCase)
			&& string.Equals(left.Publisher ?? "", right.Publisher ?? "", StringComparison.OrdinalIgnoreCase)
			&& string.Equals(left.WindowClass ?? "", right.WindowClass ?? "", StringComparison.OrdinalIgnoreCase)
			&& string.Equals(left.MonitorId ?? "", right.MonitorId ?? "", StringComparison.OrdinalIgnoreCase);
	}

	private string DescribeRuleChanges(IReadOnlyList<AppRule> oldRules, IReadOnlyList<AppRule> newRules, Func<string, string> resolveName)
	{
		AppRule[] addedOrUpdatedRules = newRules.Where((AppRule value) => !oldRules.Contains(value)).ToArray();
		AppRule[] removedRules = oldRules.Where((AppRule rule) => !newRules.Any((AppRule candidate) => IsSameAppRule(candidate, rule))).ToArray();
		if (addedOrUpdatedRules.Length == 1 && removedRules.Length == 0)
		{
			return GlimbarLocalization.TranslateFormat("Saved. Over {0}: {1}.", DescribeRuleTarget(addedOrUpdatedRules[0], resolveName), GlimbarLocalization.Translate(GetBehaviourLabel(addedOrUpdatedRules[0].Behaviour)));
		}
		if (addedOrUpdatedRules.Length == 0 && removedRules.Length == 1)
		{
			return GlimbarLocalization.TranslateFormat("Saved. {0} has no rule now.", DescribeRuleTarget(removedRules[0], resolveName));
		}
		return GlimbarLocalization.TranslateFormat("Saved {0} changes. Your rules work now.", addedOrUpdatedRules.Length + removedRules.Length);
	}

	private static string DescribeRuleTarget(AppRule rule, Func<string, string> resolveName)
	{
		string displayId = GetAppRuleDisplayId(rule);
		if (displayId.Length == 0)
			return "this rule";
		return !string.IsNullOrWhiteSpace(rule.Process) ? resolveName(rule.Process) : displayId;
	}

	private string GetBehaviourLabel(AppBehaviour behaviour)
	{
		return behaviour switch
		{
			AppBehaviour.Normal => "Normal island",
			AppBehaviour.Slim => "Slim strip",
			AppBehaviour.Game => "Game strip",
			_ => "Hide",
		};
	}

	private string GetBehaviourDescription(AppBehaviour behaviour)
	{
		return behaviour switch
		{
			AppBehaviour.Normal => "The island as usual over this app, even maximized or fullscreen.",
			AppBehaviour.Slim => "A thin strip over this app, even fullscreen. Rest the pointer on it to open the island.",
			AppBehaviour.Game => "The game strip over this app: FPS, CPU, GPU and RAM, as in a game.",
			_ => "No island while this app is in front.",
		};
	}

	private IReadOnlyList<AppRule> ReplaceRule(IReadOnlyList<AppRule> rules, int index, AppRule replacement)
	{
		return rules.Select((current, position) => position == index ? replacement : current).ToArray();
	}
}
