using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public static class AgentNotifier
{
	public const int MaxNameLength = 24;

	public const int MaxNameCount = 8;

	public static bool IsValidName(string name)
	{
		string trimmedName = name.Trim();
		int length = trimmedName.Length;
		if (length > 0 && length <= 24)
		{
			return trimmedName.All((char character) =>
			{
				bool isAllowed = char.IsLetterOrDigit(character);
				if (!isAllowed)
				{
					bool isSeparator;
					switch (character)
					{
						case ' ':
						case '-':
						case '.':
						case '_':
							isSeparator = true;
							break;
						default:
							isSeparator = false;
							break;
					}
					isAllowed = isSeparator;
				}
				return isAllowed;
			});
		}
		return false;
	}

	public static string? FindName(IReadOnlyList<string> names, string name)
	{
		return names.FirstOrDefault((string candidateName) => string.Equals(candidateName, name.Trim(), StringComparison.OrdinalIgnoreCase));
	}

	public static IReadOnlyList<string> SanitizeNames(IEnumerable<string?>? names)
	{
		if (names == null)
		{
			return Array.Empty<string>();
		}
		List<string> validNames = new List<string>(8);
		foreach (var name in names)
		{
			if (name == null || !IsValidName(name))
			{
				continue;
			}
			string trimmedName = name.Trim();
			if (FindName(validNames, trimmedName) == null)
			{
				validNames.Add(trimmedName);
				if (validNames.Count == 8)
				{
					break;
				}
			}
		}
		return validNames;
	}

	public static string BuildNotifyUrl(string name, int port)
	{
		return $"http://127.0.0.1:{port}/agent?source=custom&name={Uri.EscapeDataString(name.Trim())}";
	}

	public static string BuildInstructions(string name, int port)
	{
		if (!IsValidName(name))
		{
			throw new ArgumentException("Not a valid agent name.", "name");
		}
		string value = BuildNotifyUrl(name, port);
		return $"# Glimbar: show \"{name.Trim()}\" on the island. Send one of these at each moment.\n# Events: start, thinking, working, waiting (it needs you), done, error, end.\n# Optional: detail (what it is doing), session (one id per run), cwd (its project folder).\n\n# cmd, PowerShell or bash (in a .bat file, write each % as %%):\ncurl.exe -s -m 2 \"{value}&event=working&detail=Running%20tests&session=run-1\"\ncurl.exe -s -m 2 \"{value}&event=waiting&detail=Approve%20the%20deploy%3F&session=run-1\"\ncurl.exe -s -m 2 \"{value}&event=done&session=run-1\"\n\n# PowerShell, as JSON:\nInvoke-RestMethod -Method Post -TimeoutSec 2 -Uri \"{value}\" -ContentType \"application/json; charset=utf-8\" -Body (@{"{"} event = \"working\"; detail = \"Running tests\"; session = \"run-1\"; cwd = (Get-Location).Path {"}"} | ConvertTo-Json)\n\n# A harness with Claude Code-style hooks: make this the hook's command; it forwards the hook JSON as is.\ncurl.exe -s -m 2 --data-binary \"@-\" \"{value}\"";
	}
}
