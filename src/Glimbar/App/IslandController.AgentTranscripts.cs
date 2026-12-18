using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Agents;
using Glimbar.Rendering;
using Glimbar.Core.Protocol;

namespace Glimbar.App;

internal sealed partial class IslandController
{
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
			(string, double) tuple = (_transcriptTitlesByPath.TryGetValue(transcriptPath, out (string, double) value) ? value : ("", double.NegativeInfinity));
			bool codex = item.Agent == AgentKind.Codex;
			if (nowSeconds - tuple.Item2 < (codex ? 3.0 : ((tuple.Item1.Length > 0) ? 30.0 : 3.0)))
			{
				continue;
			}
			_transcriptTitlesByPath[transcriptPath] = (tuple.Item1, nowSeconds);
			_refreshingTranscriptTitles = true;
			Task.Run(() =>
			{
				try
				{
					string sessionName = codex ? CodexThreadTitles.Find(item.SessionId) : TextFilePreviewReader.ReadSessionName(transcriptPath);
					if (sessionName != tuple.Item1)
					{
						PostToMainThread(() =>
						{
							UpdateAgentTranscriptTitle(transcriptPath, sessionName, nowSeconds);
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
					InvalidateIsland();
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

	private void UpdateAgentTranscriptTitle(string path, string title, double nowSeconds)
	{
		_missingTranscriptPaths.Remove(path);
		_transcriptTitlesByPath[path] = (title, nowSeconds);
		if (_transcriptTitlesByPath.Count > 32)
		{
			HashSet<string> activeTranscriptPaths = (from session in _agentSessions.Sessions
													 select session.Transcript).ToHashSet();
			foreach (string item in _transcriptTitlesByPath.Keys.Where((string item) => !activeTranscriptPaths.Contains(item)).ToList())
			{
				_transcriptTitlesByPath.Remove(item);
			}
		}
		_agentTitles = _transcriptTitlesByPath.Where((KeyValuePair<string, (string Name, double CheckedAt)> keyValuePair) => keyValuePair.Value.Name.Length > 0).ToDictionary((KeyValuePair<string, (string Name, double CheckedAt)> keyValuePair) => keyValuePair.Key, (KeyValuePair<string, (string Name, double CheckedAt)> keyValuePair) => keyValuePair.Value.Name);
	}
}
