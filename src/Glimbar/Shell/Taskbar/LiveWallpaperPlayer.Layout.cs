using System.Collections.Generic;
using System.Numerics;
using Glimbar.Core.Common;
using Vortice;
using Vortice.DirectComposition;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class LiveWallpaperPlayer
{
	public void UpdateScreenLayout(ScreenRect virtualBounds, IReadOnlyList<ScreenRect> screens)
	{
		_virtualBounds = virtualBounds;
		_screens = screens;
		if (_reader != null)
		{
			var size = AlignOutputSize(ScreenVideoGeometry.ComputeThumbnailSize(_reader.DisplayWidth, _reader.DisplayHeight, screens), _reader.UsesNv12);
			if (size != _outputSize)
			{
				NeedsResize = true;
				return;
			}
		}
		RebuildScreenVisuals();
	}

	public bool TryApplyResize()
	{
		if (!NeedsResize || !HasPresentedFrame || LastError != null)
		{
			return false;
		}
		SuspendDecoder();
		if (!_suspended)
		{
			return false;
		}
		NeedsResize = false;
		RebuildScreenVisuals();
		return true;
	}

	public bool MatchesOutputSize(IReadOnlyList<ScreenRect> screens)
	{
		if (_sourceSize.Width > 0)
		{
			return AlignOutputSize(ScreenVideoGeometry.ComputeThumbnailSize(_sourceSize.Width, _sourceSize.Height, screens), _useNv12) == _outputSize;
		}
		return true;
	}

	private void RebuildScreenVisuals()
	{
		if (_compositionDevice is null || _rootVisual is null || _swapChain is null)
		{
			return;
		}
		_rootVisual.RemoveAllVisuals();
		foreach (IDCompositionVisual2 visual in _screenVisuals)
		{
			visual.Dispose();
		}
		_screenVisuals.Clear();
		foreach (ScreenRect screen in _screens)
		{
			IDCompositionVisual2 viewport = _compositionDevice.CreateVisual();
			viewport.SetOffsetX(screen.Left - _virtualBounds.Left);
			viewport.SetOffsetY(screen.Top - _virtualBounds.Top);
			viewport.SetClip(new RawRectF(0f, 0f, screen.Width, screen.Height));
			IDCompositionVisual2 content = _compositionDevice.CreateVisual();
			VideoPlacement placement = ScreenVideoGeometry.ComputePlacement(_outputSize.Width, _outputSize.Height, screen);
			content.SetTransform(Matrix3x2.CreateScale((float)placement.Scale) * Matrix3x2.CreateTranslation((float)(placement.X - (double)screen.Left), (float)(placement.Y - (double)screen.Top)));
			content.SetContent(_compositionSurface ?? _swapChain);
			viewport.AddVisual(content, false, null);
			_rootVisual.AddVisual(viewport, false, null);
			_screenVisuals.Add(content);
			_screenVisuals.Add(viewport);
		}
		_compositionDevice.Commit();
	}
}
