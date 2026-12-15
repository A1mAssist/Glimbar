using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal sealed class ExtensionSettingsSection
	{
		public required StackPanel ExtensionRowsPanel;

		public required Func<IReadOnlyList<BrowserExtension>> GetExtensions;

		public required Action<IReadOnlyList<BrowserExtension>> SaveExtensions;

		public required TextBlock StatusLabel;

		private readonly StackPanel _installed = new();
		private TextBox? _storeUrl;

		internal void RebuildExtensionRows()
		{
			_storeUrl ??= BuildAddControls();
			RebuildSearchableRows(_installed, _storeUrl, () =>
			{
				var rows = GetExtensions().Select(BuildExtensionRow).ToArray();
				if (rows.Length == 0) return;
				var section = BuildSettingsSection(rows);
				section.BorderThickness = new Thickness(0, 1, 0, 0);
				_installed.Children.Add(section);
			});
		}

		private TextBox BuildAddControls()
		{
			var dialog = new ExtensionAddDialog
			{
				ExtensionSection = this,
				StoreUrlBox = CreateTextBox("", 230.0),
				AddButton = CreateSaveButton("Add")
			};
			dialog.StoreUrlBox.TextChanged += dialog.OnExtensionTextChanged;
			dialog.StoreUrlBox.KeyDown += dialog.OnExtensionKeyDown;
			dialog.AddButton.Click += dialog.OnAddExtensionClick;
			var urlEditor = BuildInlineEditorWithSave(dialog.StoreUrlBox, dialog.AddButton);
			ExtensionRowsPanel.Children.Add(_installed);
			ExtensionRowsPanel.Children.Add(BuildSettingsSection(
				BuildSettingRow(Labels.AddAnExtension, urlEditor),
				BuildSettingRow(Labels.LoadAnUnpackedFolder,
					CreateTextButton("Choose folder…", ChooseUnpackedExtension))));
			ExtensionRowsPanel.Children.Add(StatusLabel);
			return dialog.StoreUrlBox;
		}

		private UIElement BuildExtensionRow(BrowserExtension extension)
		{
			var toggle = new ToggleSwitch(extension.Enabled) { VerticalAlignment = VerticalAlignment.Center };
			toggle.Toggled += enabled => SaveExtensions(GetExtensions()
				.Select(item => item.Folder == extension.Folder ? item with { Enabled = enabled } : item)
				.ToList().AsReadOnly());
			var remove = CreateTextButton("Remove", () => RemoveExtension(extension));
			remove.Margin = new Thickness(10, 0, 0, 0);
			var controls = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center,
				Children = { toggle, remove }
			};
			return BuildSettingRow(ExtensionText(extension), controls);
		}

		private void RemoveExtension(BrowserExtension extension)
		{
			SaveExtensions(GetExtensions().Where(item => item.Folder != extension.Folder).ToList().AsReadOnly());
			_ = ChromeExtensionInstaller.DeleteStoreFilesAfterUnloadAsync(extension);
			StatusLabel.Text = GlimbarLocalization.TranslateFormat("Removed {0}.", extension.Name);
			RebuildExtensionRows();
		}

		internal void ChooseUnpackedExtension()
		{
			OpenFolderDialog openFolderDialog = new OpenFolderDialog
			{
				Title = GlimbarLocalization.Translate("Choose an unpacked extension folder")
			};
			if (openFolderDialog.ShowDialog() != true)
			{
				return;
			}
			var (unpackedExtension, loadError) = ChromeExtensionInstaller.LoadUnpackedExtension(openFolderDialog.FolderName);
			if (unpackedExtension is null)
			{
				StatusLabel.Text = GlimbarLocalization.Translate(loadError);
				return;
			}
			SaveExtensions(GetExtensions().Where(item => item.Folder != unpackedExtension.Folder)
				.Append(unpackedExtension).ToList().AsReadOnly());
			StatusLabel.Text = GlimbarLocalization.TranslateFormat("Added {0}.", unpackedExtension.Name);
			RebuildExtensionRows();
		}
	}
}
