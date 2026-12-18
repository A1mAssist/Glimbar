using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal sealed class MessageDialogService
{
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private readonly Func<Window?> _settingsWindowOwner;
	private Window? _messageDialogWindow;

	internal MessageDialogService(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
		WindowIconService icons, WindowControlFactory controls, Func<Window?> settingsWindowOwner)
	{
		_uiThread = uiThread;
		_theme = theme;
		_chrome = chrome;
		_icons = icons;
		_controls = controls;
		_settingsWindowOwner = settingsWindowOwner;
	}

	internal bool ShowBlockingMessageDialog(string title, string message, string primaryText, string secondaryText, bool activate = false)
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

	private Window CreateMessageDialog(string title, string message, string primaryText, string secondaryText, Action onPrimary)
	{
		Window dialog = new Window
		{
			Title = GlimbarLocalization.Translate(title),
			Width = 340.0,
			SizeToContent = SizeToContent.Height,
			ShowInTaskbar = false,
			WindowStartupLocation = WindowStartupLocation.CenterScreen,
			FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
			FontFamily = _theme.BodyFontFamily,
			Icon = _icons.GetApplicationIcon()
		};
		if (_settingsWindowOwner() is { IsVisible: true } owner)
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
					Foreground = _theme.PrimaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0),
					TextWrapping = TextWrapping.Wrap
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(message),
					Foreground = _theme.SecondaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 12.5,
					Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
					TextWrapping = TextWrapping.Wrap
				}
			}
		};
		body.MouseLeftButtonDown += delegate
		{
			_chrome.TryDragWindow(dialog);
		};
		Button primary = _controls.CreateTextButton(primaryText, () =>
		{
			onPrimary();
			dialog.Close();
		});
		primary.Background = _theme.AccentBrush;
		primary.Foreground = _theme.OnAccentTextBrush;
		primary.FontWeight = FontWeights.SemiBold;
		primary.Template = _theme.CreateTourButtonTemplate();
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
			focusButton = _controls.CreateTextButton(secondaryText, dialog.Close);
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
		_chrome.ConfigureDialogWindow(dialog, new StackPanel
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
			_icons.ApplyProcessWindowIcons(dialog);
		};
		dialog.Loaded += delegate
		{
			focusButton.Focus();
		};
		return dialog;
	}

	internal void ConfirmStoreAppUninstall(AppSettings settings, string target, Action fallback)
	{
		_uiThread.GetDispatcher().BeginInvoke((Func<Task>)(async () =>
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
			_theme.ApplyThemeSettings(settings);
			bool confirmed = ShowBlockingMessageDialog(GlimbarLocalization.TranslateFormat("Uninstall {0}?", app.Name),
				GlimbarLocalization.Translate("The app and its data on this PC will be removed."), "Uninstall", "Cancel", true);
			if (confirmed && !await StoreAppUninstaller.TryUninstallAsync(app))
				fallback();
		}));
	}

	internal void ShowInformationDialog(AppSettings settings, string title, string message)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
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
				_theme.ApplyThemeSettings(settings);
				ShowBlockingMessageDialog(title, message, "OK", "");
			}
		}));
	}

	internal void ShowBorderlessCapturePrompt(AppSettings settings, Action onContinueWithoutCapture, Action onCaptureReady)
	{
		_uiThread.GetDispatcher().BeginInvoke((Func<Task>)(async () =>
		{
			Window? activeDialog = _messageDialogWindow;
			if (activeDialog != null)
			{
				activeDialog.Closed += delegate
				{
					ShowBorderlessCapturePrompt(settings, onContinueWithoutCapture, onCaptureReady);
				};
			}
			else
			{
				_theme.ApplyThemeSettings(settings);
				if (BorderlessCapturePermission.IsSupported())
				{
					if (ShowBlockingMessageDialog("Glass and NVIDIA Instant Replay", "NVIDIA Instant Replay is on. Glimbar can keep Glass while it runs, and show the island in your recordings, if Windows lets it see the windows behind the island without a border. Windows asks you once.", "Allow", "Not now"))
					{
						bool permissionGranted = BorderlessCapturePermission.IsAccessGranted();
						if (!permissionGranted)
						{
							permissionGranted = await BorderlessCapturePermission.RequestAccessAsync();
						}
						if (permissionGranted)
						{
							onCaptureReady();
						}
						else if (ShowBlockingMessageDialog("Glass in screenshots and recordings", "Windows did not allow Glimbar to capture windows without a border. You can allow it in Windows Settings, under Privacy & security, Screenshot borders.", "Open Windows Settings", "OK"))
						{
							BorderlessCapturePermission.OpenPrivacySettings();
						}
					}
				}
				else if (ShowBlockingMessageDialog("Glass and NVIDIA Instant Replay", "NVIDIA Instant Replay is on. While it runs, Glass can't show what's behind the island, so Glimbar uses Pure black instead. To use Glass, turn off Instant Replay in the NVIDIA overlay (Alt+Z), or choose another look.", "Choose another look", "OK"))
				{
					onContinueWithoutCapture();
				}
			}
		}));
	}
}
