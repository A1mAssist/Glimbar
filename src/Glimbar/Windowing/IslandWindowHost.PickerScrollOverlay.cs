using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const double PickerScrollThumbInset = 2.0;
	private const double PickerScrollThumbWidth = 4.0;
	private const double PickerScrollThumbHitWidth = 12.0;
	private const double PickerScrollThumbRightInset = 4.0;

	private static Grid WrapPickerListBox(ListBox listBox)
	{
		ScrollViewer.SetVerticalScrollBarVisibility(listBox, ScrollBarVisibility.Hidden);
		listBox.Padding = new Thickness(0.0, 0.0, 10.0, 0.0);
		var overlay = new PickerScrollOverlay(listBox);
		return overlay.Container;
	}

	private sealed class PickerScrollOverlay
	{
		private readonly ListBox _listBox;
		private readonly Grid _container = new();
		private readonly Border _thumb;
		private readonly Border _thumbBar;
		private readonly TranslateTransform _thumbOffset = new();
		private ScrollViewer? _scrollViewer;
		private bool _dragging;
		private double _dragStartY;
		private double _dragStartOffset;

		public Grid Container => _container;

		public PickerScrollOverlay(ListBox listBox)
		{
			_listBox = listBox;
			_thumbBar = new Border
			{
				Width = PickerScrollThumbWidth,
				HorizontalAlignment = HorizontalAlignment.Right,
				Margin = new Thickness(0.0, 0.0, PickerScrollThumbRightInset, 0.0),
				CornerRadius = new CornerRadius(PickerScrollThumbWidth / 2.0),
				Background = _themeForegroundBrush,
			};
			_thumb = new Border
			{
				Width = PickerScrollThumbHitWidth,
				HorizontalAlignment = HorizontalAlignment.Right,
				VerticalAlignment = VerticalAlignment.Top,
				Background = Brushes.Transparent,
				Opacity = 0.24,
				Cursor = Cursors.SizeNS,
				RenderTransform = _thumbOffset,
				Visibility = Visibility.Collapsed,
				Child = _thumbBar
			};
			Panel.SetZIndex(_thumb, 1);
			_thumb.MouseLeftButtonDown += OnThumbMouseDown;
			_thumb.MouseMove += OnThumbMouseMove;
			_thumb.MouseLeftButtonUp += OnThumbMouseUp;
			_thumb.MouseWheel += OnThumbMouseWheel;
			_thumb.LostMouseCapture += OnThumbLostCapture;
			_thumb.MouseEnter += (_, _) => UpdateThumbOpacity();
			_thumb.MouseLeave += (_, _) => UpdateThumbOpacity();
			_container.Children.Add(listBox);
			_container.Children.Add(_thumb);
			_container.SizeChanged += (_, _) => UpdateThumb();
			listBox.Loaded += OnListBoxLoaded;
		}

		private void OnListBoxLoaded(object sender, RoutedEventArgs e)
		{
			_scrollViewer = FindScrollViewer(_listBox);
			if (_scrollViewer is null)
				return;
			_scrollViewer.ScrollChanged += (_, _) => UpdateThumb();
			_scrollViewer.SizeChanged += (_, _) => UpdateThumb();
			UpdateThumb();
		}

		private void UpdateThumb()
		{
			if (_scrollViewer is null || _scrollViewer.ScrollableHeight <= 0.5
				|| _scrollViewer.ExtentHeight <= 0.0 || _scrollViewer.ViewportHeight <= 0.0
				|| _container.ActualHeight <= PickerScrollThumbInset * 2.0)
			{
				_thumb.Visibility = Visibility.Collapsed;
				return;
			}

			double trackHeight = _container.ActualHeight - PickerScrollThumbInset * 2.0;
			double viewportFraction = Math.Clamp(
				_scrollViewer.ViewportHeight / Math.Max(_scrollViewer.ExtentHeight, _scrollViewer.ViewportHeight),
				0.0, 1.0);
			double thumbHeight = Math.Clamp(trackHeight * viewportFraction, 32.0, trackHeight);
			double travel = Math.Max(0.0, trackHeight - thumbHeight);
			double progress = _scrollViewer.ScrollableHeight > 0.0
				? _scrollViewer.VerticalOffset / _scrollViewer.ScrollableHeight
				: 0.0;
			_thumb.Height = thumbHeight;
			_thumbOffset.Y = PickerScrollThumbInset + travel * Math.Clamp(progress, 0.0, 1.0);
			_thumb.Visibility = Visibility.Visible;
		}

		private void OnThumbMouseDown(object sender, MouseButtonEventArgs e)
		{
			if (_scrollViewer is null || _scrollViewer.ScrollableHeight <= 0.0)
				return;
			_dragging = true;
			_dragStartY = e.GetPosition(_container).Y;
			_dragStartOffset = _scrollViewer.VerticalOffset;
			_thumb.CaptureMouse();
			UpdateThumbOpacity();
			e.Handled = true;
		}

		private void OnThumbMouseMove(object sender, MouseEventArgs e)
		{
			if (!_dragging || _scrollViewer is null || _scrollViewer.ScrollableHeight <= 0.0)
				return;
			double trackHeight = Math.Max(1.0, _container.ActualHeight - PickerScrollThumbInset * 2.0);
			double travel = Math.Max(1.0, trackHeight - _thumb.Height);
			double delta = e.GetPosition(_container).Y - _dragStartY;
			double offset = _dragStartOffset + delta / travel * _scrollViewer.ScrollableHeight;
			_scrollViewer.ScrollToVerticalOffset(Math.Clamp(offset, 0.0, _scrollViewer.ScrollableHeight));
			e.Handled = true;
		}

		private void OnThumbMouseUp(object sender, MouseButtonEventArgs e)
		{
			if (!_dragging)
				return;
			_thumb.ReleaseMouseCapture();
			_dragging = false;
			UpdateThumbOpacity();
			e.Handled = true;
		}

		private void OnThumbLostCapture(object sender, MouseEventArgs e)
		{
			_dragging = false;
			UpdateThumbOpacity();
		}

		private void OnThumbMouseWheel(object sender, MouseWheelEventArgs e)
		{
			if (_scrollViewer is null || _scrollViewer.ScrollableHeight <= 0.0 || e.Delta == 0)
				return;
			if (e.Delta > 0)
				_scrollViewer.LineUp();
			else
				_scrollViewer.LineDown();
			e.Handled = true;
		}

		private void UpdateThumbOpacity()
		{
			_thumb.Opacity = _dragging ? 0.60 : _thumb.IsMouseOver ? 0.44 : 0.24;
		}

		private static ScrollViewer? FindScrollViewer(DependencyObject root)
		{
			if (root is ScrollViewer scrollViewer)
				return scrollViewer;
			int count = VisualTreeHelper.GetChildrenCount(root);
			for (int index = 0; index < count; index++)
			{
				if (FindScrollViewer(VisualTreeHelper.GetChild(root, index)) is { } found)
					return found;
			}
			return null;
		}
	}
}
