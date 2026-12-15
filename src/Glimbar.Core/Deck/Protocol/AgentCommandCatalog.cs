using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents;

namespace Glimbar.Core.Deck.Protocol;

public static class AgentCommandCatalog
{
	public const int MaxTypedTextLength = 4000;

	public static string? GetLaunchCommand(AgentKind agent)
	{
		return agent switch
		{
			AgentKind.Claude => "/clear",
			AgentKind.Codex => "/new",
			_ => null,
		};
	}

	public static bool IsSupportedAgent(AgentKind agent)
	{
		if ((uint)agent <= 1u)
		{
			return true;
		}
		return false;
	}

	public static IReadOnlyList<KeyStep> BuildTypeTextSteps(string rawText)
	{
		string source = string.Join(" ", from line in rawText.Split(new char[2] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
										 select line.Trim() into line
										 where line.Length > 0
										 select line);
		source = new string(new ReadOnlySpan<char>(source.Where((char character) => !char.IsControl(character)).ToArray()));
		if (source.Length > 4000)
		{
			source = source.Substring(0, 4000);
		}
		if (source.Length == 0)
		{
			return Array.Empty<KeyStep>();
		}
		return Array.AsReadOnly<KeyStep>(new KeyStep[3]
		{
			KeyStep.TypeText(source),
			KeyStep.Pause(GetTypingPauseMs(source.Length)),
			KeyStep.Enter
		});
	}

	public static IReadOnlyList<KeyStep> BuildEscapeSteps(AgentKind agent)
	{
		if (!IsSupportedAgent(agent))
		{
			return Array.Empty<KeyStep>();
		}
		return [KeyStep.Escape];
	}

	public static IReadOnlyList<KeyStep> BuildLaunchSteps(AgentKind agent, bool includeEscape)
	{
		string? text = GetLaunchCommand(agent);
		if (text == null)
		{
			return Array.Empty<KeyStep>();
		}
		List<KeyStep> list = new List<KeyStep>();
		if (includeEscape && IsSupportedAgent(agent))
		{
			list.AddRange(Array.AsReadOnly<KeyStep>(new KeyStep[2]
			{
				KeyStep.Escape,
				KeyStep.Pause(600)
			}));
		}
		list.AddRange(Array.AsReadOnly<KeyStep>(new KeyStep[3]
		{
			KeyStep.TypeText(text),
			KeyStep.Pause(GetTypingPauseMs(text.Length)),
			KeyStep.Enter
		}));
		return list;
	}

	internal static int GetTypingPauseMs(int length)
	{
		return Math.Min(3000, 900 + length * 5);
	}
}
