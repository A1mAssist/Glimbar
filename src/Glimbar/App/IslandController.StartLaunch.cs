using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record StartLaunch
	{
		private const double ShowTimeoutSeconds = 3;
		private const double LaunchTimeoutSeconds = 120;
		private const double AfterCloseTimeoutSeconds = 10;
		private const double ForegroundGraceSeconds = 1.5;

		public nint Monitor { get; set; }
		public HashSet<nint> Known { get; set; }
		public nint FrontBefore { get; set; }
		public double OpenedAt { get; set; }
		public bool Shown { get; set; }
		public double? ClosedAt { get; set; }

		public StartLaunch(nint monitor, HashSet<nint> known, nint frontBefore, double openedAt, bool shown = false,
			double? closedAt = null)
		{
			Monitor = monitor;
			Known = known;
			FrontBefore = frontBefore;
			OpenedAt = openedAt;
			Shown = shown;
			ClosedAt = closedAt;
		}

		public void Deconstruct(out nint monitor, out HashSet<nint> known, out nint frontBefore, out double openedAt,
			out bool shown, out double? closedAt)
		{
			monitor = Monitor;
			known = Known;
			frontBefore = FrontBefore;
			openedAt = OpenedAt;
			shown = Shown;
			closedAt = ClosedAt;
		}

		internal StartLaunch? ObserveForeground(double nowSeconds, bool startInForeground, Func<nint, bool> isCursorOnMonitor)
		{
			if (startInForeground)
				return Shown && ClosedAt is null ? this : this with { Shown = true, ClosedAt = null };

			if (!Shown)
				return nowSeconds - OpenedAt > ShowTimeoutSeconds ? null : this;

			if (ClosedAt.HasValue)
				return this;

			// Only a dismissal on the monitor that opened Start can begin a launch.
			return isCursorOnMonitor(Monitor) ? this with { ClosedAt = nowSeconds } : null;
		}

		internal bool HasExpired(double nowSeconds) =>
			(ClosedAt is double closed && nowSeconds - closed > AfterCloseTimeoutSeconds) ||
			nowSeconds - OpenedAt > LaunchTimeoutSeconds;

		internal TaskWindow? SelectWindow(IReadOnlyList<TaskWindow> windows, nint foreground, double nowSeconds,
			bool appsOnOwnScreen, Func<nint, bool> isCursorOnMonitor)
		{
			var opened = windows.FirstOrDefault(window => !Known.Contains(window.Handle));
			if (opened != null)
				return opened;

			// A single-instance app may bring an existing window forward instead of opening one.
			if (ClosedAt is double closed && nowSeconds - closed < ForegroundGraceSeconds &&
				foreground != FrontBefore && appsOnOwnScreen && isCursorOnMonitor(Monitor))
			{
				return windows.FirstOrDefault(window => window.Handle == foreground);
			}

			return null;
		}
	}
}
