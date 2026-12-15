using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static bool ShowBlockingMessageDialog(string title, string message, string primaryText, string secondaryText, bool activate = false)
	{
		Window? activeDialog = _messageDialogWindow;
		if (activeDialog != null)
		{
			activeDialog.Activate();
			return false;
		}
		bool accepted = false;
		Window dialog = CreateMessageDialog(title, message, primaryText, secondaryText, () =>
		{
			accepted = true;
		});
		if (activate)
		{
			dialog.ShowActivated = true;
			dialog.ContentRendered += delegate
			{
				dialog.Activate();
			};
		}
		_messageDialogWindow = dialog;
		try
		{
			dialog.ShowDialog();
		}
		finally
		{
			_messageDialogWindow = null;
		}
		return accepted;
	}

	private static Window CreateMessageDialog(string title, string message, string primaryText, string secondaryText, Action onPrimary)
	{
		Window dialog = new Window
		{
			Title = GlimbarLocalization.Translate(title),
			Width = 340.0,
			SizeToContent = SizeToContent.Height,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterScreen,
			FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
			FontFamily = _bodyFontFamily,
			Icon = GetApplicationIcon()
		};
		if (_settingsWindow is { IsVisible: true } owner)
		{
			dialog.Owner = owner;
			dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
		}
		else
		{
			dialog.Topmost = true;
			dialog.ShowActivated = false;
		}
		StackPanel body = new StackPanel
		{
			Background = Brushes.Transparent,
			Children =
			{
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(title),
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0),
					TextWrapping = TextWrapping.Wrap
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(message),
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 12.5,
					Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
					TextWrapping = TextWrapping.Wrap
				}
			}
		};
		body.MouseLeftButtonDown += delegate
		{
			TryDragWindow(dialog);
		};
		Button primary = CreateTextButton(primaryText, () =>
		{
			onPrimary();
			dialog.Close();
		});
		primary.Background = _accentBrush;
		primary.Foreground = _onAccentTextBrush;
		primary.FontWeight = FontWeights.SemiBold;
		primary.Template = CreateTourButtonTemplate();
		primary.Padding = new Thickness(16.0, 6.0, 16.0, 6.0);
		var buttons = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0, 18, 0, 0),
			Children = { primary }
		};
		Button focusButton = primary;
		if (secondaryText.Length > 0)
		{
			focusButton = CreateTextButton(secondaryText, dialog.Close);
			focusButton.Margin = new Thickness(8, 0, 0, 0);
			buttons.Children.Add(focusButton);
		}
		dialog.KeyDown += (object obj, KeyEventArgs keyEvent) =>
		{
			if (keyEvent.Key == Key.Escape)
			{
				dialog.Close();
			}
		};
		ConfigureDialogWindow(dialog, new StackPanel
		{
			Margin = new Thickness(20.0),
			Children =
			{
				body,
				buttons
			}
		}, 18.0, false, false, false);
		dialog.SourceInitialized += delegate
		{
			ApplyProcessWindowIcons(dialog);
		};
		dialog.Loaded += delegate
		{
			focusButton.Focus();
		};
		return dialog;
	}

	internal static void ConfirmStoreAppUninstall(AppSettings settings, string target, Action fallback)
	{
		GetUiDispatcher().BeginInvoke((Func<Task>)(async () =>
		{
			if (_messageDialogWindow is { } activeDialog)
			{
				activeDialog.Activate();
				return;
			}

			StoreApp? app = await Task.Run(() => StoreAppUninstaller.TryResolveUninstallableApp(target));
			if (app is null)
			{
				fallback();
				return;
			}
			ApplyThemeSettings(settings);
			bool confirmed = ShowBlockingMessageDialog(GlimbarLocalization.TranslateFormat("Uninstall {0}?", app.Name),
				GlimbarLocalization.Translate("The app and its data on this PC will be removed."), "Uninstall", "Cancel", true);
			if (confirmed && !await StoreAppUninstaller.TryUninstallAsync(app))
				fallback();
		}));
	}

	public static void ShowInformationDialog(AppSettings settings, string title, string message)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			Window? activeDialog = _messageDialogWindow;
			if (activeDialog != null)
			{
				activeDialog.Closed += delegate
				{
					ShowInformationDialog(settings, title, message);
				};
			}
			else
			{
				ApplyThemeSettings(settings);
				ShowBlockingMessageDialog(title, message, "OK", "");
			}
		}));
	}
}
