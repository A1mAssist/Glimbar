using System;

namespace Glimbar.Core.Deck.Protocol;

public static class AgentMemoryPath
{
	public const string MemoriesFolderName = "memories";

	public static bool IsWithinMemoriesPath(string workspacePath, string candidatePath)
	{
		if (workspacePath.Length == 0 || candidatePath.Length == 0)
		{
			return false;
		}
		string text = NormalizePath(candidatePath) + "/memories";
		string text2 = NormalizePath(workspacePath);
		if (!text2.Equals(text, StringComparison.OrdinalIgnoreCase))
		{
			return text2.StartsWith(text + "/", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static string NormalizePath(string path)
	{
		return path.Replace('\\', '/').TrimEnd('/');
	}
}
