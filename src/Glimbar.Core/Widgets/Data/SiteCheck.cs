using System;

namespace Glimbar.Core.Widgets.Data;

public sealed record SiteCheck
{
	public bool Up { get; set; }

	public int? Status { get; set; }

	public double? Milliseconds { get; set; }

	public DateTimeOffset At { get; set; }

	public SiteCheck(bool up, int? status, double? milliseconds, DateTimeOffset at)
	{
		Up = up;
		Status = status;
		Milliseconds = milliseconds;
		At = at;
	}

	public void Deconstruct(out bool up, out int? status, out double? milliseconds, out DateTimeOffset at)
	{
		up = Up;
		status = Status;
		milliseconds = Milliseconds;
		at = At;
	}
}
