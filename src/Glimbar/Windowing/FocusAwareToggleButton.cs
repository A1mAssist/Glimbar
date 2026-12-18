using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Glimbar.Windowing;

internal sealed class FocusAwareToggleButton : ToggleButton
{
	public static readonly DependencyProperty IsKeyboardFocusVisibleProperty = DependencyProperty.Register(
		nameof(IsKeyboardFocusVisible), typeof(bool), typeof(FocusAwareToggleButton), new PropertyMetadata(false));

	public FocusAwareToggleButton()
	{
		FocusVisualStyle = null;
	}

	public bool IsKeyboardFocusVisible
	{
		get => (bool)GetValue(IsKeyboardFocusVisibleProperty);
		private set => SetValue(IsKeyboardFocusVisibleProperty, value);
	}

	protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
	{
		base.OnGotKeyboardFocus(e);
		if (InputManager.Current.MostRecentInputDevice is KeyboardDevice)
			IsKeyboardFocusVisible = true;
	}

	protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
	{
		IsKeyboardFocusVisible = false;
		base.OnLostKeyboardFocus(e);
	}

	protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
	{
		IsKeyboardFocusVisible = false;
		base.OnPreviewMouseDown(e);
	}
}
