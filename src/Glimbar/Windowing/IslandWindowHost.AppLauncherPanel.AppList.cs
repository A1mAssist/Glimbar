using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private const string NonLetterGroup = "#";
		private const int LetterPickerColumns = 7;

		private FrameworkElement CreateStartFolderGlyph()
		{
			var image = new System.Windows.Controls.Image
			{
				Width = 24.0,
				Height = 24.0,
				Source = IslandWindowHost.GetFolderIcon()
			};
			RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
			return image;
		}

		private void BuildAllAppsLetterPicker()
		{
			_showingLetterPicker = true;
			ClearSelectedRowVisual();
			_rows.Clear();
			_rowIndex = -1;
			var available = _startMenuItems.Select(item => StartMenuAppAlphabet.GetInitial(item.Name)).ToHashSet(StringComparer.Ordinal);
			var letters = Enumerable.Range('A', 26).Select(code => ((char)code).ToString()).Prepend(NonLetterGroup);
			UniformGrid uniformGrid = new UniformGrid
			{
				Columns = LetterPickerColumns,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			foreach (string letter in letters)
			{
				bool enabled = available.Contains(letter);
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = letter,
						Foreground = (enabled ? _primaryTextBrush : _secondaryTextBrush),
						Opacity = (enabled ? 1.0 : 0.45),
						FontFamily = _bodyFontFamily,
						FontSize = 18.0,
						FontWeight = FontWeights.SemiBold,
						HorizontalAlignment = HorizontalAlignment.Center,
						VerticalAlignment = VerticalAlignment.Center
					},
					Width = 52.0,
					Height = 52.0,
					Margin = new Thickness(3.0),
					IsEnabled = enabled,
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate()
				};
				button.Click += delegate
				{
					BuildHomeView(letter, resetScroll: false);
				};
				uniformGrid.Children.Add(button);
			}
			_contentHost.Content = uniformGrid;
		}
	}
}
