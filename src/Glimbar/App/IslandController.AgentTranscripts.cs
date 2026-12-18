using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;
using Glimbar.Rendering;
using Glimbar.Core.Protocol;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly record struct TranscriptTitleCache(string Name, double CheckedAt, long Length, long ModifiedTicks);
	private readonly Dictionary<string, (long Length, long ModifiedTicks)> _codexCompletionChecks = new Dictionary<string, (long, long)>();
	private double _nextCodexCompletionCheckAt;
	private volatile bool _checkingCodexCompletion;

	private void RefreshCodexTranscriptCompletion(double nowSeconds)
	{
		if (_checkingCodexCompletion || nowSeconds < _nextCodexCompletionCheckAt)
		{
			return;
		}
		_nextCodexCompletionCheckAt = nowSeconds + 1.0;
		foreach (AgentSession session in _agentSessions.Sessions)
		{
			string path = session.Transcript;
			if (session.Agent != AgentKind.Codex || path.Length == 0
				|| session.State is not (AgentState.Working or AgentState.Waiting))
			{
				continue;
			}
			long length;
			long modifiedTicks;
			try
			{
				var file = new FileInfo(path);
				if (!file.Exists)
				{
					continue;
				}
				length = file.Length;
				modifiedTicks = file.LastWriteTimeUtc.Ticks;
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				continue;
			}
			if (_codexCompletionChecks.TryGetValue(path, out var seen) && seen.Length == length && seen.ModifiedTicks == modifiedTicks)
			{
				continue;
			}
			_codexCompletionChecks[path] = (length, modifiedTicks);
			_checkingCodexCompletion = true;
			AgentSession observed = session;
			Task.Run(() =>
			{
				bool finished = false;
				try
				{
					finished = CodexTranscriptCompletion.HasFinishedTurn(path, observed.LastEvent);
				}
				finally
				{
					_checkingCodexCompletion = false;
				}
				if (finished)
				{
					PostToMainThread(() =>
					{
						AgentSession? current = FindAgentSession(_agentSessions, (observed.Agent, observed.SessionId));
						if (current is null || current.LastEvent != observed.LastEvent
							|| current.State is not (AgentState.Working or AgentState.Waiting))
						{
							// A signal arrived while the file was read; check the unchanged file again.
							if (current?.State is AgentState.Working or AgentState.Waiting)
								_codexCompletionChecks.Remove(path);
							return;
						}
						_pendingAgentSignals.Enqueue(new AgentSignal(AgentKind.Codex, observed.SessionId, observed.Folder, AgentSignalKind.Done));
						InvalidateIsland();
					});
				}
			});
			return;
		}
	}

	private void RefreshAgentTranscriptTitles(double nowSeconds)
	{
		if (_refreshingTranscriptTitles)
		{
			return;
		}
		foreach (AgentSession item in _agentSessions.Sessions)
		{
			string transcriptPath = item.Transcript;
			if (transcriptPath.Length == 0)
			{
				continue;
			}
			TranscriptTitleCache cached = _transcriptTitlesByPath.TryGetValue(transcriptPath, out TranscriptTitleCache value)
				? value
				: new TranscriptTitleCache("", double.NegativeInfinity, -1, 0);
			bool codex = item.Agent == AgentKind.Codex;
			if (nowSeconds - cached.CheckedAt < (codex ? 3.0 : ((cached.Name.Length > 0) ? 30.0 : 3.0)))
			{
				continue;
			}
			_transcriptTitlesByPath[transcriptPath] = cached with { CheckedAt = nowSeconds };
			_refreshingTranscriptTitles = true;
			Task.Run(() =>
			{
				bool redraw = true;
				try
				{
					var file = new FileInfo(transcriptPath);
					if (codex)
					{
						string threadName = CodexThreadTitles.Find(item.SessionId);
						if (threadName == cached.Name)
						{
							redraw = false;
							return;
						}
						long transcriptLength = file.Exists ? file.Length : 0;
						long transcriptModified = file.Exists ? file.LastWriteTimeUtc.Ticks : 0;
						PostToMainThread(() =>
						{
							UpdateAgentTranscriptTitle(transcriptPath, threadName, nowSeconds, transcriptLength, transcriptModified);
						});
					}
					else
					{
						if (!file.Exists)
						{
							throw new FileNotFoundException("Transcript is not there", transcriptPath);
						}
						long length = file.Length;
						long modifiedTicks = file.LastWriteTimeUtc.Ticks;
						if (length == cached.Length && modifiedTicks == cached.ModifiedTicks)
						{
							redraw = false;
							return;
						}
						string sessionName = TextFilePreviewReader.ReadSessionName(transcriptPath);
						PostToMainThread(() =>
						{
							UpdateAgentTranscriptTitle(transcriptPath, sessionName, nowSeconds, length, modifiedTicks);
						});
					}
				}
				catch (Exception exception) when (exception is FileNotFoundException || exception is DirectoryNotFoundException)
				{
					PostToMainThread(() =>
					{
						LogMissingTranscriptOnce(transcriptPath);
					});
				}
				catch (Exception readError)
				{
					AppLogger.Log("Agent name: " + readError.GetType().Name + ": " + readError.Message);
				}
				finally
				{
					_refreshingTranscriptTitles = false;
					if (redraw)
					{
						InvalidateIsland();
					}
				}
			});
			break;
		}
	}

	private void LogMissingTranscriptOnce(string path)
	{
		if (_missingTranscriptPaths.Count >= 32)
		{
			_missingTranscriptPaths.Clear();
		}
		if (_missingTranscriptPaths.Add(path))
		{
			AppLogger.Log($"Agent name: a session's transcript is not there ({Path.GetFileName(path)}); looked for again every {3.0:0} s");
		}
	}

	private void UpdateAgentTranscriptTitle(string path, string title, double nowSeconds, long length, long modifiedTicks)
	{
		_missingTranscriptPaths.Remove(path);
		string previousName = _transcriptTitlesByPath.TryGetValue(path, out TranscriptTitleCache previous) ? previous.Name : "";
		_transcriptTitlesByPath[path] = new TranscriptTitleCache(title, nowSeconds, length, modifiedTicks);
		bool pruned = false;
		if (_transcriptTitlesByPath.Count > 32)
		{
			HashSet<string> activeTranscriptPaths = (from session in _agentSessions.Sessions
													 select session.Transcript).ToHashSet();
			foreach (string item in _transcriptTitlesByPath.Keys.Where((string item) => !activeTranscriptPaths.Contains(item)).ToList())
			{
				_transcriptTitlesByPath.Remove(item);
				pruned = true;
			}
		}
		if (previousName == title && !pruned)
		{
			return;
		}
		var titles = new Dictionary<string, string>();
		foreach (var pair in _transcriptTitlesByPath)
		{
			if (pair.Value.Name.Length > 0)
			{
				titles[pair.Key] = pair.Value.Name;
			}
		}
		_agentTitles = titles;
	}
}
