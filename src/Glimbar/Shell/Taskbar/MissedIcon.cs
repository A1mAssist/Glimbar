using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal sealed record MissedIcon
{
	public TrayRecoveryCandidate Candidate { get; set; }

	public nint Window { get; set; }

	public TrayRecord Record => Candidate.Record;

	public string ExecutablePath => Candidate.ExecutablePath;

	public IReadOnlyList<int> ProcessIds => Candidate.ProcessIds;

	public TrayClick Click => Candidate.Click;

	public MissedIcon(TrayRecoveryCandidate candidate, nint window)
	{
		this.Candidate = candidate;
		this.Window = window;
	}
}
