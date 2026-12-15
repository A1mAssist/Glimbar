using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static SettingText WebShortcutText(WebPin pin) => new(string.IsNullOrEmpty(pin.Name) ? pin.Url : pin.Name, pin.Url);

	private sealed partial class GeneralSettingsPage
	{
		private Action? _refreshWebShortcuts;

		private void BuildWebWorkspace()
		{
			var panel = GetOrCreatePanel("Web workspace");
			panel.Children.Add(CreateSectionHeading("Web"));
			panel.Children.Add(BuildSettingsSection(BuildToggleRow(Labels.WebTab,
				Current.WebPanel, Toggle((state, enabled) => state with { WebPanel = enabled }))));
			panel.Children.Add(CreateSectionHeading("Website shortcuts"));
			var editor = CreateTextBox("", 210);
			var add = CreateSaveButton("Add");
			var feedback = CreateTextBlock("", _accentTextBrush, 12);
			feedback.Visibility = Visibility.Collapsed;
			var rows = new StackPanel();
			panel.Children.Add(BuildSettingsSection(BuildSettingRow(Labels.AddWebsite, BuildInlineEditorWithSave(editor, add), feedback: feedback), rows));

			AppSettings? displayed = null;
			void Refresh()
			{
				var settings = Latest;
				if (displayed != null && displayed.WebPins == settings.WebPins && displayed.HiddenWebSites == settings.HiddenWebSites) return;
				displayed = settings;
				RebuildSearchableRows(rows, editor, () =>
				{
					foreach (var site in BrowserChromeController.BuiltInSites)
					{
						rows.Children.Add(BuildToggleRow(new(site.Name, site.Url), !settings.HiddenWebSites.Contains(site.Key), enabled =>
						{
							Update(current => current with
							{
								HiddenWebSites = enabled ? current.HiddenWebSites.Where(key => key != site.Key).ToArray()
									: current.HiddenWebSites.Append(site.Key).Distinct().ToArray()
							});
							return enabled;
						}));
					}
					foreach (var pin in settings.WebPins)
					{
						var remove = CreateTextButton("Remove", () =>
						{
							Update(current => current with { WebPins = current.WebPins.Where(item => item.Url != pin.Url).ToArray() });
							Refresh();
						});
						AutomationProperties.SetName(remove, GlimbarLocalization.Translate("Remove") + " · " + pin.Name);
						rows.Children.Add(BuildSettingRow(WebShortcutText(pin), remove));
					}
				});
			}
			_refreshWebShortcuts = Refresh;

			void AddSite()
			{
				string input = editor.Text.Trim();
				string address = input.Contains("://", StringComparison.Ordinal) ? input : "https://" + input;
				if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0)
				{
					feedback.Text = GlimbarLocalization.Translate("Enter an HTTP or HTTPS address without a username or password.");
					feedback.Visibility = Visibility.Visible;
					return;
				}
				if (BrowserUrlMatcher.IsKnownUrl(uri.AbsoluteUri, Latest.WebPins.Select(pin => pin.Url),
					BrowserChromeController.BuiltInSites.Where(site => !Latest.HiddenWebSites.Contains(site.Key)).Select(site => site.Url)))
				{
					feedback.Text = GlimbarLocalization.Translate("This site is already in your shortcuts.");
					feedback.Visibility = Visibility.Visible;
					return;
				}
				var pin = new WebPin(TextLinkParser.GetDisplayHost(uri), uri.AbsoluteUri);
				Update(current => IslandController.PinWebSite(current, pin));
				editor.Clear();
				ShowSaveButtonConfirmation(add, "Added");
				Refresh();
			}
			editor.TextChanged += (_, _) =>
			{
				feedback.Visibility = Visibility.Collapsed;
				SetSaveButtonEnabled(add, !string.IsNullOrWhiteSpace(editor.Text));
			};
			add.Click += (_, _) => AddSite();
			editor.KeyDown += (_, e) =>
			{
				if (e.Key != Key.Enter || !add.IsEnabled) return;
				e.Handled = true;
				AddSite();
			};
			Refresh();
			panel.Children.Add(CreateSectionHeading("Browser extensions"));
			panel.Children.Add(BuildBrowserExtensionsEditor(() => Latest.WebExtensions,
				items => CompleteSettingsChange(current => current with { WebExtensions = items })));
		}
	}
}
