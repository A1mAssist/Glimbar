using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Glimbar.Core.Deck.Protocol;

public static class DeckActionKeyMap
{
	public const string PcMic = "pc:mic";

	public const string PcDesktop = "pc:desktop";

	public const string SystemLock = "sys:lock";

	public const string SystemSleep = "sys:sleep";

	public const string SystemRestart = "sys:restart";

	public const string SystemShutdown = "sys:shutdown";

	public const string ApplicationPrefix = "app:";

	public const string ChoicePrefix = "choice:";

	public const int MaxActionCount = 48;

	public const string MovieFull = "movie:full";

	public const string MoviePlay = "movie:play";

	public const string MediaPlayPause = "media:play-pause";

	public const string MediaNext = "media:next";

	public const string MediaPrevious = "media:prev";

	public const string GameShot = "game:shot";

	public const string GameRecord = "game:record";

	public const string WorkSnip = "work:snip";

	private const ushort _keyAlt = 18;

	private const ushort _keyControl = 17;

	private const ushort _keyLeftWindows = 91;

	private const ushort _keyTab = 9;

	private const ushort _keyEscape = 27;

	private const ushort _keySpace = 32;

	private const ushort _keyLeft = 37;

	private const ushort _keyRight = 39;

	private const ushort _keyF4 = 115;

	private const ushort _keyF5 = 116;

	private const ushort _keyB = 66;

	private const ushort _keyC = 67;

	private const ushort _keyG = 71;

	private const ushort _keyV = 86;

	private const ushort _keyZ = 90;

	private const ushort _mediaNextTrack = 176;

	private const ushort _mediaPreviousTrack = 177;

	private const ushort _mediaPlayPause = 179;

	private const ushort _mediaMute = 173;

	private static readonly (DeckAction Action, ushort[]? Keys)[] _actionKeyBindings =
	[
		(new DeckAction("media:prev", "Previous", "media", "prev"), new ushort[1] { 177 }),
		(new DeckAction("media:play-pause", "Play", "media", "play-pause"), new ushort[1] { 179 }),
		(new DeckAction("media:next", "Next", "media", "next"), new ushort[1] { 176 }),
		(new DeckAction("media:mute", "Mute", "media", "mute"), new ushort[1] { 173 }),
		(new DeckAction("game:bar", "Game Bar", "game", "game"), new ushort[2] { 91, 71 }),
		(new DeckAction("game:shot", "Screenshot", "game", "camera"), null),
		(new DeckAction("game:clip", "Save clip", "game", "clip"), new ushort[3] { 91, 18, 71 }),
		(new DeckAction("game:record", "Record", "game", "record"), null),
		(new DeckAction("game:switch", "Switch", "game", "switch"), new ushort[2] { 18, 9 }),
		(new DeckAction("pc:mic", "Mic", "game", "mic"), null),
		(new DeckAction("present:start", "Start", "present", "play"), new ushort[1] { 116 }),
		(new DeckAction("present:prev", "Back", "present", "left"), new ushort[1] { 37 }),
		(new DeckAction("present:next", "Next slide", "present", "right"), new ushort[1] { 39 }),
		(new DeckAction("present:black", "Black screen", "present", "blank"), new ushort[1] { 66 }),
		(new DeckAction("present:end", "End", "present", "stop"), new ushort[1] { 27 }),
		(new DeckAction("movie:play", "Play", "movie", "play-pause"), new ushort[1] { 32 }),
		(new DeckAction("movie:back", "Back", "movie", "left"), new ushort[1] { 37 }),
		(new DeckAction("movie:forward", "Forward", "movie", "right"), new ushort[1] { 39 }),
		(new DeckAction("movie:mute", "Mute", "movie", "mute"), new ushort[1] { 173 }),
		(new DeckAction("movie:full", "Full screen", "movie", "full"), null),
		(new DeckAction("work:snip", "Snip", "work", "snip"), null),
		(new DeckAction("work:tasks", "All windows", "work", "tasks"), new ushort[2] { 91, 9 }),
		(new DeckAction("work:switch", "Switch", "work", "switch"), new ushort[2] { 18, 9 }),
		(new DeckAction("work:copy", "Copy", "work", "copy"), new ushort[2] { 17, 67 }),
		(new DeckAction("work:paste", "Paste", "work", "paste"), new ushort[2] { 17, 86 }),
		(new DeckAction("work:undo", "Undo", "work", "undo"), new ushort[2] { 17, 90 }),
		(new DeckAction("work:close", "Close window", "work", "close", Confirm: true), new ushort[2] { 18, 115 }),
		(new DeckAction("pc:desktop", "Desktop", "work", "desktop"), null),
		(new DeckAction("sys:lock", "Lock", "sys", "lock"), null),
		(new DeckAction("sys:sleep", "Sleep", "sys", "sleep", Confirm: true), null),
		(new DeckAction("sys:restart", "Restart", "sys", "restart", Confirm: true), null),
		(new DeckAction("sys:shutdown", "Shut down", "sys", "power", Confirm: true), null)
	];

	private static readonly Dictionary<string, ushort[]> _keysById = new(StringComparer.Ordinal);

	public static IReadOnlyList<DeckAction> BuiltInActions { get; }

	public static string GetActions(string label)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(label.ToUpperInvariant());
		return "app:" + Convert.ToHexString(SHA256.HashData(bytes), 0, 8).ToLowerInvariant();
	}

	public static IReadOnlyList<ushort>? TryGetKeys(string actionId)
	{
		return _keysById.GetValueOrDefault(actionId);
	}

	static DeckActionKeyMap()
	{
		var actions = new List<DeckAction>(_actionKeyBindings.Length);
		foreach (var (action, keys) in _actionKeyBindings)
		{
			actions.Add(action);
			if (keys is not null)
				_keysById.Add(action.Id, keys);
		}
		BuiltInActions = actions.AsReadOnly();
	}
}
