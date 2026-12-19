using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Agents;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Protocol;
using Glimbar.Rendering;

namespace Glimbar.App.Features.Agents;

internal sealed class AgentTranscriptTracker
{
	private readonly record struct TranscriptTitleCache(string Name, double CheckedAt, long Length, long ModifiedTicks);

	private readonly record struct TranscriptStatCache(long Length, long ModifiedTicks, double CheckedAt);

	private const double TranscriptStatMaxAgeSeconds = 1.0;

	private readonly Func<AgentSession?> _activeSession;
	private readonly Func<AgentSessionCollection> _sessions;
	private readonly Action<Action> _post;
	private readonly Action _invalidateIsland;
	private readonly Action<AgentSignal> _enqueueSignal;

	private readonly Dictionary<string, TranscriptTitleCache> _transcriptTitlesByPath = new Dictionary<string, TranscriptTitleCache>();
	private IReadOnlyDictionary<string, string> _agentTitles = new Dictionary<string, string>();
	private volatile bool _refreshingTranscriptTitles;
	private readonly HashSet<string> _missingTranscriptPaths = new HashSet<string>();

	private readonly Dictionary<string, (long Length, long ModifiedTicks)> _codexCompletionChecks = new Dictionary<string, (long, long)>();
	private double _nextCodexCompletionCheckAt;
	private volatile bool _checkingCodexCompletion;
	private readonly CodexTranscriptTailReader _codexCompletion = new CodexTranscriptTailReader();
	private readonly Dictionary<string, TranscriptStatCache> _transcriptStats = new Dictionary<string, TranscriptStatCache>(StringComparer.OrdinalIgnoreCase);

	private string _lastTranscriptPath = "";
	private long _lastTranscriptLength = -1;
	private long _lastTranscriptWriteTicks;
	private double _lastTranscriptCheckAt;
	private volatile AgentSummary? _activeAgentSummary;
	private volatile bool _readingTranscript;
	private volatile TextFilePreviewReader? _transcriptReader;

	internal AgentTranscriptTracker(
		Func<AgentSession?> activeSession,
		Func<AgentSessionCollection> sessions,
		Action<Action> post,
		Action invalidateIsland,
		Action<AgentSignal> enqueueSignal)
	{
		_activeSession = activeSession;
		_sessions = sessions;
		_post = post;
		_invalidateIsland = invalidateIsland;
		_enqueueSignal = enqueueSignal;
	}

	internal IReadOnlyDictionary<string, string> Titles => _agentTitles;

	internal AgentSummary? ActiveSummary => _activeAgentSummary;

	internal void ResetPreview()
	{
		_activeAgentSummary = null;
		_lastTranscriptPath = "";
		_lastTranscriptLength = -1;
		_lastTranscriptWriteTicks = 0;
		_lastTranscriptCheckAt = 0;
		_transcriptReader = null;
	}

	internal void ResetSessionPreview()
	{
		_activeAgentSummary = null;
		_lastTranscriptPath = "";
		_lastTranscriptLength = -1;
		_lastTranscriptWriteTicks = 0;
	}

	internal void EnterListeningPlaceholder()
	{
		_activeAgentSummary = AgentSummary.Empty;
		_transcriptReader = null;
	}

	internal void RefreshPreview(double nowSeconds)
	{
		string? path = _activeSession()?.Transcript;
		if (string.IsNullOrEmpty(path) || _readingTranscript || nowSeconds - _lastTranscriptCheckAt < 1)
			return;

		_lastTranscriptCheckAt = nowSeconds;
		if (!TryGetTranscriptStat(path, nowSeconds, out long length, out long writeTicks))
			return;
		if (path == _lastTranscriptPath && length == _lastTranscriptLength && writeTicks == _lastTranscriptWriteTicks)
			return;

		_readingTranscript = true;
		string observedPath = path;
		var cached = _transcriptReader;
		var reader = cached?.Path == path ? cached : new TextFilePreviewReader(path);
		Task.Run(() =>
		{
			try
			{
				var summary = reader.ReadSummary();
				_post(() =>
				{
					if (_activeSession()?.Transcript != observedPath)
						return;
					_transcriptReader = reader;
					_activeAgentSummary = summary;
					_lastTranscriptPath = observedPath;
					_lastTranscriptLength = length;
					_lastTranscriptWriteTicks = writeTicks;
				});
			}
			catch (Exception exception)
			{
				AppLogger.Log("Agent transcript: " + exception.Message);
			}
			finally
			{
				_readingTranscript = false;
				_invalidateIsland();
			}
		});
	}

	internal void RefreshCodexCompletion(double nowSeconds)
	{
		if (_checkingCodexCompletion || nowSeconds < _nextCodexCompletionCheckAt)
			return;
		_nextCodexCompletionCheckAt = nowSeconds + 1.0;
		foreach (AgentSession session in _sessions().Sessions)
		{
			string path = session.Transcript;
			if (session.Agent != AgentKind.Codex || path.Length == 0
				|| session.State is not (AgentState.Working or AgentState.Waiting))
			{
				continue;
			}
			if (!TryGetTranscriptStat(path, nowSeconds, out long length, out long modifiedTicks))
				continue;
			if (_codexCompletionChecks.TryGetValue(path, out var seen) && seen.Length == length && seen.ModifiedTicks == modifiedTicks)
				continue;
			_codexCompletionChecks[path] = (length, modifiedTicks);
			_checkingCodexCompletion = true;
			AgentSession observed = session;
			Task.Run(() =>
			{
				bool finished = false;
				try
				{
					finished = _codexCompletion.HasFinishedTurn(path, length, modifiedTicks, observed.LastEvent);
				}
				finally
				{
					_checkingCodexCompletion = false;
				}
				if (finished)
				{
					_post(() =>
					{
						AgentSession? current = _sessions().Sessions.FirstOrDefault(item =>
							item.Agent == observed.Agent && item.SessionId == observed.SessionId);
						if (current is null || current.LastEvent != observed.LastEvent
							|| current.State is not (AgentState.Working or AgentState.Waiting))
						{
							// A signal arrived while the file was read; check the unchanged file again.
							if (current?.State is AgentState.Working or AgentState.Waiting)
								_codexCompletionChecks.Remove(path);
							return;
						}
						_enqueueSignal(new AgentSignal(AgentKind.Codex, observed.SessionId, observed.Folder, AgentSignalKind.Done));
					});
				}
			});
			return;
		}
	}

	private bool TryGetTranscriptStat(string path, double nowSeconds, out long length, out long modifiedTicks)
	{
		if (_transcriptStats.TryGetValue(path, out TranscriptStatCache cached)
			&& nowSeconds >= cached.CheckedAt && nowSeconds - cached.CheckedAt < TranscriptStatMaxAgeSeconds)
		{
			length = cached.Length;
			modifiedTicks = cached.ModifiedTicks;
			return true;
		}
		try
		{
			var file = new FileInfo(path);
			if (!file.Exists)
			{
				_transcriptStats.Remove(path);
				length = 0;
				modifiedTicks = 0;
				return false;
			}
			length = file.Length;
			modifiedTicks = file.LastWriteTimeUtc.Ticks;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			_transcriptStats.Remove(path);
			length = 0;
			modifiedTicks = 0;
			return false;
		}
		if (_transcriptStats.Count >= 64)
			_transcriptStats.Clear();
		_transcriptStats[path] = new TranscriptStatCache(length, modifiedTicks, nowSeconds);
		return true;
	}

	internal void RefreshTitles(double nowSeconds)
	{
		if (_refreshingTranscriptTitles)
			return;
		foreach (AgentSession item in _sessions().Sessions)
		{
			string transcriptPath = item.Transcript;
			if (transcriptPath.Length == 0)
				continue;
			TranscriptTitleCache cached = _transcriptTitlesByPath.TryGetValue(transcriptPath, out TranscriptTitleCache value)
				? value
				: new TranscriptTitleCache("", double.NegativeInfinity, -1, 0);
			bool codex = item.Agent == AgentKind.Codex;
			if (nowSeconds - cached.CheckedAt < (codex ? 3.0 : ((cached.Name.Length > 0) ? 30.0 : 3.0)))
				continue;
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
						_post(() =>
						{
							UpdateAgentTranscriptTitle(transcriptPath, threadName, nowSeconds, transcriptLength, transcriptModified);
						});
					}
					else
					{
						if (!file.Exists)
							throw new FileNotFoundException("Transcript is not there", transcriptPath);
						long length = file.Length;
						long modifiedTicks = file.LastWriteTimeUtc.Ticks;
						if (length == cached.Length && modifiedTicks == cached.ModifiedTicks)
						{
							redraw = false;
							return;
						}
						string sessionName = TextFilePreviewReader.ReadSessionName(transcriptPath);
						_post(() =>
						{
							UpdateAgentTranscriptTitle(transcriptPath, sessionName, nowSeconds, length, modifiedTicks);
						});
					}
				}
				catch (Exception exception) when (exception is FileNotFoundException || exception is DirectoryNotFoundException)
				{
					_post(() =>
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
						_invalidateIsland();
				}
			});
			break;
		}
	}

	private void LogMissingTranscriptOnce(string path)
	{
		if (_missingTranscriptPaths.Count >= 32)
			_missingTranscriptPaths.Clear();
		if (_missingTranscriptPaths.Add(path))
			AppLogger.Log($"Agent name: a session's transcript is not there ({Path.GetFileName(path)}); looked for again every {3.0:0} s");
	}

	private void UpdateAgentTranscriptTitle(string path, string title, double nowSeconds, long length, long modifiedTicks)
	{
		_missingTranscriptPaths.Remove(path);
		string previousName = _transcriptTitlesByPath.TryGetValue(path, out TranscriptTitleCache previous) ? previous.Name : "";
		_transcriptTitlesByPath[path] = new TranscriptTitleCache(title, nowSeconds, length, modifiedTicks);
		bool pruned = false;
		if (_transcriptTitlesByPath.Count > 32)
		{
			HashSet<string> activeTranscriptPaths = (from session in _sessions().Sessions
													 select session.Transcript).ToHashSet();
			foreach (string item in _transcriptTitlesByPath.Keys.Where((string item) => !activeTranscriptPaths.Contains(item)).ToList())
			{
				_transcriptTitlesByPath.Remove(item);
				pruned = true;
			}
		}
		if (previousName == title && !pruned)
			return;
		var titles = new Dictionary<string, string>();
		foreach (var pair in _transcriptTitlesByPath)
		{
			if (pair.Value.Name.Length > 0)
				titles[pair.Key] = pair.Value.Name;
		}
		_agentTitles = titles;
	}
}
