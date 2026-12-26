using System;
using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct PreviewWindow(nint Handle, string Title, bool Active, bool Minimized,
	float WorkAreaWidth, float WorkAreaHeight)
{
	public PreviewWindow(nint handle, string title, bool active, bool minimized)
		: this(handle, title, active, minimized, 0f, 0f)
	{
		(WorkAreaWidth, WorkAreaHeight) = MonitorWorkAreaQuery.GetWorkAreaSize(handle, minimized);
	}

	public void Deconstruct(out nint handle, out string title, out bool active, out bool minimized)
	{
		handle = Handle;
		title = Title;
		active = Active;
		minimized = Minimized;
	}
}

internal sealed class PreviewWindowList(Func<nint, string, bool, PreviewWindow> measure)
{
	private const double GeometryCheckSeconds = 0.25;
	private PreviewWindow[] _windows = [];
	private IReadOnlyList<TaskWindow>? _source;
	private double _checkAt;

	internal void Invalidate() => _checkAt = double.NegativeInfinity;

	internal IReadOnlyList<PreviewWindow> Update(TaskbarApp app, double nowSeconds, bool dragging)
	{
		// Shell and WinEvents refresh immediately. Also sample through a drag and once on release;
		// the timer covers silent programmatic resizes without polling every HWND on each frame.
		var source = app.Windows;
		PreviewWindow[]? changed = _windows.Length == source.Count ? null : new PreviewWindow[source.Count];
		bool refresh = changed != null || dragging || nowSeconds >= _checkAt || !ReferenceEquals(_source, source);
		for (int i = 0; i < source.Count; i++)
		{
			var window = source[i];
			string title = window.Title.Length > 0 ? window.Title : app.Name;
			var before = i < _windows.Length ? _windows[i] : default;
			if (!refresh && before.Handle == window.Handle && before.Title == title && before.Active == window.IsActive)
				continue;
			var next = measure(window.Handle, title, window.IsActive);
			if (_windows.Length != source.Count || before != next)
				(changed ??= (PreviewWindow[])_windows.Clone())[i] = next;
		}
		_source = source;
		if (refresh)
			_checkAt = dragging ? nowSeconds : nowSeconds + GeometryCheckSeconds;
		if (changed != null) _windows = changed;
		return _windows;
	}
}
