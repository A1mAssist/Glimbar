using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Xml;
using Glimbar.Core.Store;

namespace Glimbar.Core.Security;

public static class BlockMapParser
{
	public const int BufferSizeBytes = 65536;

	private const string _blockMapNamespace = "http://schemas.microsoft.com/appx/2010/blockmap";

	private const string _sha256Algorithm = "http://www.w3.org/2001/04/xmlenc#sha256";

	public static IReadOnlyDictionary<string, BlockMapFile>? TryParse(string xml)
	{
		try
		{
			return Parse(xml);
		}
		catch (Exception exception) when (exception is XmlException or FormatException or InvalidDataException)
		{
			return null;
		}
	}

	public static IReadOnlyDictionary<string, BlockMapFile> Parse(string xml)
	{
		var files = new Dictionary<string, BlockMapFile>(StringComparer.OrdinalIgnoreCase);
		using XmlReader xmlReader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
		{
			DtdProcessing = DtdProcessing.Prohibit,
			XmlResolver = null
		});
		if (!xmlReader.ReadToFollowing("BlockMap", _blockMapNamespace))
		{
			throw new InvalidDataException("no block map");
		}
		if (xmlReader.GetAttribute("HashMethod") != _sha256Algorithm)
		{
			throw new InvalidDataException("not SHA-256");
		}
		while (xmlReader.ReadToFollowing("File", _blockMapNamespace))
		{
			string name = xmlReader.GetAttribute("Name") ?? throw new InvalidDataException("a file without a name");
			long size = long.Parse(xmlReader.GetAttribute("Size") ?? "-1", CultureInfo.InvariantCulture);
			var blocks = new List<byte[]>();
			if (!xmlReader.IsEmptyElement)
			{
				using XmlReader file = xmlReader.ReadSubtree();
				while (file.ReadToFollowing("Block", _blockMapNamespace))
				{
					string hash = file.GetAttribute("Hash") ?? throw new InvalidDataException("a block without a hash");
					blocks.Add(Convert.FromBase64String(hash));
				}
			}
			files[name] = new BlockMapFile(name, size, blocks);
		}
		if (files.Count == 0)
		{
			throw new InvalidDataException("no files");
		}
		return files;
	}

	public static BlockMatch CompareStream(Stream stream, BlockMapFile expected)
	{
		try
		{
			byte[] buffer = new byte[BufferSizeBytes];
			byte[] blockHash = new byte[SHA256.HashSizeInBytes];
			long totalBytes = 0;
			int blockIndex = 0;
			int bytesRead;
			do
			{
				bytesRead = ReadFully(stream, buffer);
				if (bytesRead == 0)
				{
					break;
				}
				totalBytes += bytesRead;
				if (blockIndex >= expected.Blocks.Count)
				{
					return BlockMatch.Changed;
				}
				SHA256.HashData(buffer.AsSpan(0, bytesRead), blockHash);
				if (!CryptographicOperations.FixedTimeEquals(blockHash, expected.Blocks[blockIndex]))
				{
					return BlockMatch.Changed;
				}
				blockIndex++;
			}
			while (bytesRead >= BufferSizeBytes);
			return totalBytes != expected.Size || blockIndex != expected.Blocks.Count ? BlockMatch.Changed : BlockMatch.Same;
		}
		catch (IOException)
		{
			return BlockMatch.Unreadable;
		}
	}

	private static int ReadFully(Stream stream, byte[] buffer)
	{
		int filled = 0;
		while (filled < buffer.Length)
		{
			int count = stream.Read(buffer, filled, buffer.Length - filled);
			if (count == 0)
			{
				break;
			}
			filled += count;
		}
		return filled;
	}
}
