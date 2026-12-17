using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayIconExtractor
{
	public const int MaxAttempts = 3;

	public static double? GetRetryDelaySeconds(int attempt)
	{
		return attempt switch
		{
			0 => (double?)6.0,
			1 => 40.0,
			_ => null,
		};
	}

	public static TrayRecoverySelection SelectMissingTrayIcons(
		IEnumerable<TrayRecord> records,
		IReadOnlyCollection<TrayLiveIcon> liveIcons,
		Func<string, IReadOnlyList<TrayProcessImage>> getRunningProcessesByName,
		Func<string?, string> normalizeExecutablePath,
		Func<string, TrayClick?> resolveClick)
	{
		HashSet<int> liveProcessIds = new HashSet<int>();
		HashSet<string> livePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> liveKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (TrayLiveIcon liveIcon in liveIcons)
		{
			if (liveIcon.ProcessId > 0)
			{
				liveProcessIds.Add(liveIcon.ProcessId);
			}
			string normalizedPath = normalizeExecutablePath(liveIcon.ExecutablePath);
			if (normalizedPath.Length == 0)
			{
				normalizedPath = normalizeExecutablePath(liveIcon.Program);
			}
			if (normalizedPath.Length > 0)
			{
				livePaths.Add(normalizedPath);
			}
			if (liveIcon.Key.Length > 0)
			{
				liveKeys.Add(liveIcon.Key);
			}
		}

		Dictionary<string, List<TrayRecord>> recordsByExecutable = new Dictionary<string, List<TrayRecord>>(StringComparer.OrdinalIgnoreCase);
		List<string> executableOrder = new List<string>();
		List<TrayRecoveryRejection> rejections = new List<TrayRecoveryRejection>();
		foreach (TrayRecord record in records)
		{
			// A real picture is required: legacy IconStreams records carry no bitmap,
			// and synthesizing an empty or guessed image cannot reproduce the owner's
			// tray identity, callback message or click behaviour.
			byte[]? picture = record.Picture;
			if (record.ProcessName.Length == 0 || IsExplorerRecord(record))
			{
				continue;
			}
			if (picture == null || picture.Length == 0)
			{
				rejections.Add(new TrayRecoveryRejection(record, "", TrayRecoverySkipReason.InvalidSnapshot));
				continue;
			}
			string executablePath = normalizeExecutablePath(record.Program);
			if (executablePath.Length == 0)
			{
				rejections.Add(new TrayRecoveryRejection(record, "", TrayRecoverySkipReason.InvalidPath));
				continue;
			}
			if (!recordsByExecutable.TryGetValue(executablePath, out List<TrayRecord>? recordsForExecutable))
			{
				recordsForExecutable = new List<TrayRecord>();
				recordsByExecutable.Add(executablePath, recordsForExecutable);
				executableOrder.Add(executablePath);
			}
			recordsForExecutable.Add(record);
		}

		List<TrayRecoveryCandidate> candidates = new List<TrayRecoveryCandidate>();
		foreach (string executablePath in executableOrder)
		{
			List<TrayRecord> recordsForExecutable = recordsByExecutable[executablePath];
			string processName = recordsForExecutable[0].ProcessName;
			List<int> matchingProcessIds = new List<int>();
			foreach (TrayProcessImage process in getRunningProcessesByName(processName))
			{
				if (process.ProcessId > 0
					&& normalizeExecutablePath(process.ExecutablePath).Equals(executablePath, StringComparison.OrdinalIgnoreCase)
					&& !matchingProcessIds.Contains(process.ProcessId))
				{
					matchingProcessIds.Add(process.ProcessId);
				}
			}
			if (matchingProcessIds.Count == 0)
			{
				foreach (TrayRecord record in recordsForExecutable)
				{
					rejections.Add(new TrayRecoveryRejection(record, executablePath, TrayRecoverySkipReason.NotRunning));
				}
				continue;
			}

			bool executableHasLiveIcon = livePaths.Contains(executablePath)
				|| matchingProcessIds.Any(liveProcessIds.Contains)
				|| recordsForExecutable.Any(record => liveKeys.Contains(record.Key));
			if (executableHasLiveIcon)
			{
				foreach (TrayRecord record in recordsForExecutable)
				{
					rejections.Add(new TrayRecoveryRejection(record, executablePath, TrayRecoverySkipReason.AlreadyLive));
				}
				continue;
			}

			TrayRecoveryCandidate? candidate = null;
			foreach (TrayRecord record in recordsForExecutable)
			{
				TrayClick? click = resolveClick(record.Key);
				if (click is { } resolvedClick && TrayIconCache.IsUsableClick(resolvedClick))
				{
					candidate = new TrayRecoveryCandidate(
						record,
						executablePath,
						matchingProcessIds.ToArray(),
						resolvedClick,
						recordsForExecutable.Count);
					break;
				}
			}
			if (candidate != null)
			{
				candidates.Add(candidate);
			}
			else
			{
				foreach (TrayRecord record in recordsForExecutable)
				{
					rejections.Add(new TrayRecoveryRejection(record, executablePath, TrayRecoverySkipReason.NoClickBehavior));
				}
			}
		}

		return new TrayRecoverySelection(candidates, rejections);
	}

	private static bool IsExplorerRecord(TrayRecord record)
	{
		return record.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
	}

	public static byte[] BuildNotifyIconQuery(int ownerWindow, uint iconId, Guid iconGuid)
	{
		byte[] query = new byte[40];
		BinaryPrimitives.WriteInt32LittleEndian(query, 880096291);
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(4), 2);
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(8), 32);
		if (iconGuid != Guid.Empty)
		{
			iconGuid.TryWriteBytes(query.AsSpan(24));
			return query;
		}
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(16), ownerWindow);
		BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(20), iconId);
		return query;
	}
}
