using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Glimbar.Core.Taskbar.Model;

public readonly record struct TrayIconStreamEntry(
	int RecordIndex,
	string ExecutablePath,
	uint VisibilityPreference)
{
	public bool IsPromoted => VisibilityPreference == TrayIconStreamsReader.ShowAlwaysPreference;
}

public sealed class TrayIconStreamsParseResult
{
	public static TrayIconStreamsParseResult Unrecognized { get; } = new(false, 0, 0, 0, Array.Empty<TrayIconStreamEntry>());

	public bool IsRecognized { get; }

	public uint Version { get; }

	public uint DeclaredRecordCount { get; }

	public int ReadableRecordCount { get; }

	public bool IsComplete => IsRecognized && ReadableRecordCount == DeclaredRecordCount;

	public IReadOnlyList<TrayIconStreamEntry> Entries { get; }

	internal TrayIconStreamsParseResult(
		bool isRecognized,
		uint version,
		uint declaredRecordCount,
		int readableRecordCount,
		IReadOnlyList<TrayIconStreamEntry> entries)
	{
		IsRecognized = isRecognized;
		Version = version;
		DeclaredRecordCount = declaredRecordCount;
		ReadableRecordCount = readableRecordCount;
		Entries = entries;
	}
}

/// <summary>
/// Reads the binary history Windows 7 through 10 (including Windows 10 19045)
/// keeps in HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\
/// CurrentVersion\TrayNotify\IconStreams.
/// The stream has a 20-byte TNPersistStreamHeader followed by 1640-byte records.
/// Each record begins with a 528-byte UTF-16LE executable path whose ASCII
/// letters are rotated by 13, followed by the DWORD notification preference
/// at offset 528 (0 = show when active, 1 = never, 2 = always).
/// Only fields whose layout is backed by public parsers and a 19045 header
/// observation are decoded. The rest of the record, including any icon image,
/// owner window, UID or GUID, is not exposed because its offsets are not
/// established reliably.
/// </summary>
public static class TrayIconStreamsReader
{
	public const int HeaderSizeBytes = 20;

	public const int RecordSizeBytes = 1640;

	public const int PathFieldBytes = 528;

	public const int VisibilityOffsetBytes = PathFieldBytes;

	public const uint HeaderSignature = 0x00010001u;

	public const uint ShowWhenActivePreference = 0u;

	public const uint HidePreference = 1u;

	public const uint ShowAlwaysPreference = 2u;

	private const uint MinimumKnownVersion = 6u;

	private const uint MaximumKnownVersion = 7u;

	public static TrayIconStreamsParseResult Parse(ReadOnlySpan<byte> data)
	{
		if (data.Length < HeaderSizeBytes)
		{
			return TrayIconStreamsParseResult.Unrecognized;
		}

		uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data);
		uint version = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4, 4));
		uint signature = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8, 4));
		uint declaredCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12, 4));
		uint firstRecordOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16, 4));

		if (headerSize != HeaderSizeBytes ||
			version is < MinimumKnownVersion or > MaximumKnownVersion ||
			signature != HeaderSignature ||
			firstRecordOffset < HeaderSizeBytes ||
			firstRecordOffset > data.Length)
		{
			return TrayIconStreamsParseResult.Unrecognized;
		}

		long availableRecordBytes = data.Length - (long)firstRecordOffset;
		long availableRecords = availableRecordBytes / RecordSizeBytes;
		int readableRecordCount = (int)Math.Min((long)declaredCount, availableRecords);
		List<TrayIconStreamEntry> entries = new List<TrayIconStreamEntry>(readableRecordCount);
		for (int index = 0; index < readableRecordCount; index++)
		{
			int recordOffset = checked((int)firstRecordOffset + index * RecordSizeBytes);
			ReadOnlySpan<byte> record = data.Slice(recordOffset, RecordSizeBytes);
			if (TryReadEntry(record, index, out TrayIconStreamEntry entry))
			{
				entries.Add(entry);
			}
		}

		return new TrayIconStreamsParseResult(true, version, declaredCount, readableRecordCount, entries);
	}

	internal static string Rot13(string text)
	{
		char[] characters = text.ToCharArray();
		for (int index = 0; index < characters.Length; index++)
		{
			char character = characters[index];
			if (character is >= 'a' and <= 'z')
			{
				characters[index] = (char)('a' + (character - 'a' + 13) % 26);
			}
			else if (character is >= 'A' and <= 'Z')
			{
				characters[index] = (char)('A' + (character - 'A' + 13) % 26);
			}
		}

		return new string(characters);
	}

	private static bool TryReadEntry(ReadOnlySpan<byte> record, int recordIndex, out TrayIconStreamEntry entry)
	{
		entry = default;
		string encodedPath = Encoding.Unicode.GetString(record.Slice(0, PathFieldBytes));
		int terminatorIndex = encodedPath.IndexOf('\0');
		if (terminatorIndex <= 0)
		{
			return false;
		}

		string path = Rot13(encodedPath.Substring(0, terminatorIndex));
		if (!LooksLikeExecutablePath(path))
		{
			return false;
		}

		uint preference = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(VisibilityOffsetBytes, 4));
		if (preference > ShowAlwaysPreference)
		{
			return false;
		}

		entry = new TrayIconStreamEntry(recordIndex, path, preference);
		return true;
	}

	private static bool LooksLikeExecutablePath(string path)
	{
		if (path.Length < 5 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		for (int index = 0; index < path.Length; index++)
		{
			char character = path[index];
			if (character < 0x20 || character == '\uFFFD')
			{
				return false;
			}
		}

		bool isRooted = TaskbarAppKeyParser.LooksLikeProgramPath(path) &&
			((path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/') ||
			 path.StartsWith("\\\\", StringComparison.Ordinal));
		if (isRooted)
		{
			return true;
		}

		if (path.Length > 39 &&
			path[0] == '{' &&
			path[37] == '}' &&
			path[38] == '\\' &&
			Guid.TryParse(path.AsSpan(1, 36), out _))
		{
			return true;
		}

		if (path[0] == '%')
		{
			int variableEnd = path.IndexOf('%', 1);
			if (variableEnd > 1 && variableEnd + 1 < path.Length && path[variableEnd + 1] == '\\')
			{
				return true;
			}
		}

		return false;
	}
}
