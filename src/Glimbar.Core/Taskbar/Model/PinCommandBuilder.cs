using System;
using System.IO;

namespace Glimbar.Core.Taskbar.Model;

public static class PinCommandBuilder
{
	private const string _shellPrefix = "shell:";

	public static string ResolvePinLaunchPath(string fallbackPath, string? relaunchCommand, Func<string, bool> fileExists)
	{
		return ResolveRelaunchExecutable(relaunchCommand, fileExists) ?? fallbackPath;
	}

	public static string? GetReplacementLaunchPath(string pinPath, string? programPath, string? launchPath)
	{
		if (string.IsNullOrEmpty(programPath) || string.IsNullOrEmpty(launchPath))
		{
			return null;
		}
		if (!pinPath.Equals(programPath, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!launchPath.Equals(programPath, StringComparison.OrdinalIgnoreCase))
		{
			return launchPath;
		}
		return null;
	}

	private static string? ResolveRelaunchExecutable(string? commandLine, Func<string, bool> exists)
	{
		if (string.IsNullOrWhiteSpace(commandLine))
		{
			return null;
		}
		string command = commandLine.Trim();
		if (command.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
		{
			return command;
		}
		string arguments;
		string executablePath;
		if (command[0] == '"')
		{
			int closingQuote = command.IndexOf('"', 1);
			if (closingQuote < 0)
			{
				return null;
			}
			executablePath = command.Substring(1, closingQuote - 1);
			arguments = command.Substring(closingQuote + 1);
		}
		else
		{
			int extensionStart = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
			if (extensionStart < 0)
			{
				return null;
			}
			int extensionEnd = extensionStart + ".exe".Length;
			if (extensionEnd < command.Length && command[extensionEnd] != ' ')
			{
				return null;
			}
			executablePath = command.Substring(0, extensionEnd);
			arguments = command.Substring(extensionEnd);
		}
		if (arguments.Trim().Length > 0)
		{
			return null;
		}
		if (!Path.IsPathFullyQualified(executablePath) || !executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!exists(executablePath))
		{
			return null;
		}
		return executablePath;
	}
}
