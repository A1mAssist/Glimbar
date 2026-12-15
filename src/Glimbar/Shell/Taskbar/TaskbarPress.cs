using Glimbar.Core.Taskbar.Model;
using Glimbar.Taskbar;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal record struct TaskbarPress(TaskbarSlot Slot, TaskbarButton Button, bool Down, SKRectI SlotOnScreen, SKPointI Point = default(SKPointI));
