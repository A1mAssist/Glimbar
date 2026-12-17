using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public sealed record TrayLiveIcon(nint Window, uint Number, Guid Id, string? Program, int ProcessId)
{
	public string ExecutablePath { get; init; } = "";

	public string Key => TaskbarAppKeyParser.BuildTrayIconKey(Program, Id, Number);
}

public sealed record TrayProcessImage(int ProcessId, string ExecutablePath);

public sealed record TrayRecoveryCandidate(
	TrayRecord Record,
	string ExecutablePath,
	IReadOnlyList<int> ProcessIds,
	TrayClick Click,
	int HistoryRecordCount);

public enum TrayRecoverySkipReason
{
	InvalidSnapshot,
	InvalidPath,
	NotRunning,
	AlreadyLive,
	NoClickBehavior
}

public sealed record TrayRecoveryRejection(TrayRecord Record, string ExecutablePath, TrayRecoverySkipReason Reason);

public sealed record TrayRecoverySelection(
	IReadOnlyList<TrayRecoveryCandidate> Candidates,
	IReadOnlyList<TrayRecoveryRejection> Rejections);
