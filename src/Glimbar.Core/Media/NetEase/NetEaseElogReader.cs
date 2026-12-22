using System;
using System.IO;
using System.Text;

namespace Glimbar.Core.Media.NetEase;

public sealed class NetEaseElogReader
{
	private const int MaxReadBytes = 4 * 1024 * 1024;
	private const int MaxLineBytes = 256 * 1024;
	private const int PrefixBytes = 64;

	private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

	private readonly NetEaseElogParser _parser = new NetEaseElogParser();
	private readonly byte[] _carry = new byte[MaxLineBytes];

	private int _carryLength;
	private bool _skipLine;
	private int _processId;
	private long _offset;
	private byte[] _prefix = Array.Empty<byte>();

	public long Revision => _parser.Revision;

	public string CurrentSongId => _parser.CurrentSongId;

	public bool NeedsSupplement => _parser.NeedsSupplement;

	public NetEaseElogReader()
	{
		_parser.Reset(0);
	}

	public NetEasePlaybackSnapshot? Poll(string path, int? processId, DateTimeOffset now)
	{
		if (processId is null)
		{
			Reset(0);
			return null;
		}
		if (processId.Value != _processId)
		{
			Reset(processId.Value);
		}
		try
		{
			using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
			long size = stream.Length;
			int prefixLength = (int)Math.Min(PrefixBytes, size);
			byte[] prefix = new byte[prefixLength];
			stream.ReadExactly(prefix);
			bool prefixMatches = prefixLength >= _prefix.Length &&
				prefix.AsSpan(0, _prefix.Length).SequenceEqual(_prefix);
			if (size < _offset || !prefixMatches)
			{
				_offset = 0;
				_prefix = Array.Empty<byte>();
				_carryLength = 0;
				_skipLine = false;
				_parser.Reset(_processId);
			}
			_prefix = prefix;
			if (size > _offset)
			{
				long start = Math.Max(_offset, size - MaxReadBytes);
				if (start > _offset)
				{
					_carryLength = 0;
					_skipLine = true;
				}
				stream.Position = start;
				byte[] bytes = new byte[(int)(size - start)];
				stream.ReadExactly(bytes);
				bool replay = _offset == 0;
				_offset = size;
				Ingest(bytes, replay, now);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			ResetFileState();
			return null;
		}
		return _parser.Snapshot(now);
	}

	public NetEasePlaybackSnapshot? Snapshot(DateTimeOffset now) => _parser.Snapshot(now);

	public bool ApplySupplement(NetEaseTrackMetadata metadata) => _parser.ApplySupplement(metadata);

	private void Reset(int processId)
	{
		_processId = processId;
		_offset = 0;
		_prefix = Array.Empty<byte>();
		_carryLength = 0;
		_skipLine = false;
		_parser.Reset(processId);
	}

	private void ResetFileState()
	{
		_offset = 0;
		_prefix = Array.Empty<byte>();
		_carryLength = 0;
		_skipLine = false;
		_parser.Reset(_processId);
	}

	private void Ingest(byte[] bytes, bool replay, DateTimeOffset now)
	{
		foreach (byte encoded in bytes)
		{
			byte decoded = NetEaseElogCodec.Decode(encoded);
			if (decoded == (byte)'\n')
			{
				if (!_skipLine && _carryLength != 0)
				{
					ProcessCarriedLine(replay, now);
				}
				_carryLength = 0;
				_skipLine = false;
			}
			else if (!_skipLine)
			{
				if (_carryLength < MaxLineBytes)
				{
					_carry[_carryLength++] = decoded;
				}
				else
				{
					_carryLength = 0;
					_skipLine = true;
				}
			}
		}
	}

	private void ProcessCarriedLine(bool replay, DateTimeOffset now)
	{
		string line;
		try
		{
			line = StrictUtf8.GetString(_carry, 0, _carryLength).TrimEnd('\r');
		}
		catch (DecoderFallbackException)
		{
			return;
		}
		DateTimeOffset observedAt = now;
		if (replay)
		{
			DateTimeOffset localNow = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local);
			if (NetEaseElogTime.TryParseHistorical(line, localNow, out DateTimeOffset historical))
			{
				observedAt = historical;
			}
		}
		_parser.ProcessLine(line, observedAt);
	}
}
