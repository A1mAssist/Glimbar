using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class ExtensionAddDialog
	{
		public required TextBox StoreUrlBox;

		private bool _isInstalling;

		public required Button AddButton;

		public required ExtensionSettingsSection ExtensionSection;

		private async void AddExtension()
		{
			string storeUrl = StoreUrlBox.Text.Trim();
			if (storeUrl.Length == 0 || _isInstalling)
			{
				return;
			}
			string? extensionId = ChromeExtensionUrl.ExtractExtensionId(storeUrl);
			if (extensionId != null && ExtensionSection.GetExtensions().Any(extension => extension.Id == extensionId))
			{
				ExtensionSection.StatusLabel.Text = GlimbarLocalization.Translate("That extension is already added.");
				return;
			}
			_isInstalling = true;
			AddButton.IsEnabled = false;
			ExtensionSection.StatusLabel.Text = GlimbarLocalization.Translate("Downloading…");
			var (installedExtension, errorMessage) = await Task.Run(() => ChromeExtensionInstaller.InstallFromStoreAsync(storeUrl));
			_isInstalling = false;
			if (installedExtension is null)
			{
				ExtensionSection.StatusLabel.Text = GlimbarLocalization.Translate(errorMessage);
				SetSaveButtonEnabled(AddButton, !string.IsNullOrWhiteSpace(StoreUrlBox.Text));
				return;
			}
			ExtensionSection.SaveExtensions(ExtensionSection.GetExtensions()
				.Where(item => item.Id != installedExtension.Id).Append(installedExtension).ToList().AsReadOnly());
			ExtensionSection.StatusLabel.Text = GlimbarLocalization.TranslateFormat("Added {0}. It works in the Web drawer from the next page it opens.", installedExtension.Name);
			if (StoreUrlBox.Text.Trim() == storeUrl)
			{
				StoreUrlBox.Clear();
				ShowSaveButtonConfirmation(AddButton, "Added");
			}
			else
			{
				SetSaveButtonEnabled(AddButton, !string.IsNullOrWhiteSpace(StoreUrlBox.Text));
			}
			ExtensionSection.RebuildExtensionRows();
		}

		internal void OnExtensionTextChanged(object sender, TextChangedEventArgs e)
		{
			if (!_isInstalling)
			{
				SetSaveButtonEnabled(AddButton, !string.IsNullOrWhiteSpace(StoreUrlBox.Text));
			}
		}

		internal void OnExtensionKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				AddExtension();
			}
		}

		internal void OnAddExtensionClick(object sender, RoutedEventArgs e)
		{
			AddExtension();
		}
	}
}
