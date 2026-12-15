using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Security;

public static class WindowHandlePicker
{
	public static nint FindTargetHandle(IEnumerable<WindowLook> windows)
	{
		return windows.FirstOrDefault((WindowLook window) => !window.Own && window.Visible && !window.Minimized && !window.Cloaked && !window.Tool && !window.NeverActive && window.Titled).Handle;
	}
}
