using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class MusicSourceFilterEditor
	{
		public required string DraftFilterMode;

		public required string SavedFilterMode;

		public required IReadOnlyList<string> DraftAppIds;

		public required IReadOnlyList<string> SavedAppIds;

		public required Button SaveButton;

		public required TextBlock UnsavedChangesLabel;

		public required WrapPanel AppChipsPanel;

		public required Button AddAppButton;

		public required TextBlock FilterDescription;

		public required SettingsContext Context;

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		internal bool HasFilterChanges()
		{
			if (!(DraftFilterMode != SavedFilterMode))
			{
				return !DraftAppIds.SequenceEqual(SavedAppIds, StringComparer.OrdinalIgnoreCase);
			}
			return true;
		}

		internal void RefreshSaveState()
		{
			IslandWindowHost.SetSaveButtonEnabled(SaveButton, HasFilterChanges());
			UnsavedChangesLabel.Visibility = ((!HasFilterChanges()) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void SetFilter(string filterMode, IReadOnlyList<string> appIds)
		{
			DraftFilterMode = filterMode;
			DraftAppIds = appIds;
			RebuildAppChips();
			RefreshSaveState();
		}

		internal void RebuildAppChips()
		{
			AppChipsPanel.Children.Clear();
			AppChipsPanel.Visibility = ((DraftFilterMode == "all") ? Visibility.Collapsed : Visibility.Visible);
			foreach (string selectedApp in DraftAppIds)
			{
				Border border = IslandWindowHost.CreateCloseButton(AppDisplayNameMap.GetDisplayName(selectedApp), (Action)(() =>
				{
					SetFilter(DraftFilterMode, DraftAppIds.Where((string appId) => !IslandWindowHost.IsSameAppId(appId, selectedApp)).ToArray());
				}), !SavedAppIds.Any((string appId) => IslandWindowHost.IsSameAppId(appId, selectedApp)));
				border.ToolTip ??= selectedApp;
				AppChipsPanel.Children.Add(border);
			}
			AppChipsPanel.Children.Add(AddAppButton);
			TextBlock textBlock = FilterDescription;
			string filterMode = DraftFilterMode;
			string description;
			if (filterMode == "only")
			{
				description = ((DraftAppIds.Count != 0) ? GlimbarLocalization.Translate("The card shows music only from these apps.") : GlimbarLocalization.Translate("Add the apps the card may show. Until you add one, every app shows."));
			}
			else if (filterMode == "except")
			{
				description = ((DraftAppIds.Count != 0) ? GlimbarLocalization.Translate("The card ignores these apps.") : GlimbarLocalization.Translate("Add the apps the card should ignore."));
			}
			else
			{
				description = GlimbarLocalization.Translate("Whatever plays shows on the card.");
			}
			textBlock.Text = description;
		}

		internal void OnAddAppClick(object sender, RoutedEventArgs e)
		{
			ContextMenu contextMenu = new ContextMenu
			{
				PlacementTarget = AddAppButton,
				Placement = PlacementMode.Bottom
			};
			string[] availableIds = (Context.MediaApps?.Invoke() ?? Array.Empty<string>()).Where((string candidate) => !DraftAppIds.Any((string selectedId) => IslandWindowHost.IsSameAppId(selectedId, candidate))).OrderBy(AppDisplayNameMap.GetDisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
			if (availableIds.Length == 0)
			{
				contextMenu.Items.Add(new MenuItem
				{
					Header = GlimbarLocalization.Translate("Play something in the app first: it shows here once it plays."),
					IsEnabled = false
				});
			}
			foreach (string appId in availableIds)
			{
				string displayName = AppDisplayNameMap.GetDisplayName(appId);
				MenuItem menuItem = new MenuItem
				{
					Header = (string.Equals(displayName, appId, StringComparison.OrdinalIgnoreCase) ? displayName : (displayName + "  (" + appId + ")"))
				};
				menuItem.Click += delegate
				{
					string modeToUpdate = DraftFilterMode;
					IReadOnlyList<string> readOnlyList = DraftAppIds;
					int writeIndex = 0;
					string[] updatedApps = new string[1 + readOnlyList.Count];
					foreach (string item in readOnlyList)
					{
						updatedApps[writeIndex] = item;
						writeIndex++;
					}
					updatedApps[writeIndex] = appId;
					SetFilter(modeToUpdate, Array.AsReadOnly<string>(updatedApps));
				};
				contextMenu.Items.Add(menuItem);
			}
			contextMenu.IsOpen = true;
		}

		internal void SaveFilter()
		{
			if (!HasFilterChanges())
			{
				return;
			}
			string modeToSave = DraftFilterMode;
			IReadOnlyList<string> appsToSave = DraftAppIds;
			IslandWindowHost.RunButtonActionWithTimeout(SaveButton, (Action)(() =>
			{
				UpdateSettings(current => current with { MediaSourceMode = modeToSave, MediaSourceApps = appsToSave });
			}), (Action)(() =>
			{
				SavedFilterMode = modeToSave;
				SavedAppIds = appsToSave;
				RebuildAppChips();
				UnsavedChangesLabel.Visibility = ((!HasFilterChanges()) ? Visibility.Collapsed : Visibility.Visible);
			}), (Func<bool>)(() => DraftFilterMode != SavedFilterMode || !DraftAppIds.SequenceEqual(SavedAppIds, StringComparer.OrdinalIgnoreCase)));
		}

		internal void OnSaveFilterClick(object sender, RoutedEventArgs e)
		{
			SaveFilter();
		}

		internal void SetFilterMode(string filterMode)
		{
			SetFilter(filterMode, DraftAppIds);
		}
	}
}
