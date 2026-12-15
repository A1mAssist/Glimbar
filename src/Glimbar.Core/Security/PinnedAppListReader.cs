using System;
using System.Collections.Generic;
using System.Text;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Core.Security;

public static class PinnedAppListReader
{
	public const int HeaderSizeBytes = 20;

	public const int EntrySizeBytes = 1640;

	public const int PathFieldBytes = 528;

	public const int PinnedChoice = 2;

	public static bool IsValidCount(int count)
	{
		if (count > 0)
		{
			return count < 22000;
		}
		return false;
	}

	public static IReadOnlyList<(string Path, int Choice)> ParsePinnedEntries(ReadOnlySpan<byte> data)
	{
		List<(string, int)> entries = new List<(string, int)>();
		if (data.Length < 20)
		{
			return entries;
		}
		for (int index = 20; index + 1640 <= data.Length; index += 1640)
		{
			ReadOnlySpan<byte> entry = data.Slice(index, 1640);
			string path = Rot13(DecodeUtf16String(entry.Slice(0, 528)));
			int choice = BitConverter.ToInt32(entry.Slice(528, 4));
			if (path.Length > 0)
			{
				entries.Add((path, choice));
			}
		}
		return entries;
	}

	public static HashSet<string> ReadPinnedAppKeys(int? processCount, ReadOnlySpan<byte> data)
	{
		HashSet<string> appKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (processCount == 0)
		{
			appKeys.Add("*");
			return appKeys;
		}
		foreach (var entry in ParsePinnedEntries(data))
		{
			if (entry.Choice == 2)
			{
				string? programKey = TaskbarAppKeyParser.BuildProgramKey(entry.Path);
				if (programKey != null)
				{
					appKeys.Add(programKey);
				}
			}
		}
		return appKeys;
	}

	public static string Rot13(string text)
	{
		char[] characters = text.ToCharArray();
		for (int index = 0; index < characters.Length; index++)
		{
			char character = characters[index];
			if (character >= 'a' && character <= 'z')
			{
				characters[index] = (char)(97 + (character - 97 + 13) % 26);
			}
			else if (character >= 'A' && character <= 'Z')
			{
				characters[index] = (char)(65 + (character - 65 + 13) % 26);
			}
		}
		return new string(characters);
	}

	private static string DecodeUtf16String(ReadOnlySpan<byte> bytes)
	{
		string text = Encoding.Unicode.GetString(bytes);
		int terminatorIndex = text.IndexOf('\0');
		if (terminatorIndex < 0)
		{
			return text;
		}
		return text.Substring(0, terminatorIndex);
	}
}
