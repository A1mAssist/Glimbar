using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.UiSupport;

public static class ScreenshotKeyMap
{
	public const uint PrintScreenVirtualKey = 44u;
	public const uint SnipVirtualKey = 'S';

	// Keep ctrl for named callers. ScreenshotKeyHook supplies the state of either Windows key.
	public static ScreenshotKey ClassifyKey(uint virtualKey, bool ctrl, bool shift) => virtualKey switch
	{
		PrintScreenVirtualKey => ScreenshotKey.PrintScreen,
		SnipVirtualKey when ctrl && shift => ScreenshotKey.SnipChord,
		_ => ScreenshotKey.None
	};

	public static IReadOnlyList<KeyStroke> BuildSyntheticStrokes(
		ushort triggerKey, IReadOnlyList<ushort> heldKeys, Func<ushort, bool> isKeyDown)
	{
		// Snapshot once so we only release modifiers that this replay pressed.
		var missingKeys = heldKeys.Where(key => !isKeyDown(key)).ToArray();
		var strokes = new List<KeyStroke>(2 * (missingKeys.Length + 1));
		foreach (ushort key in missingKeys)
			strokes.Add(new KeyStroke(key, Up: false));

		strokes.Add(new KeyStroke(triggerKey, Up: false));
		strokes.Add(new KeyStroke(triggerKey, Up: true));

		for (int index = missingKeys.Length - 1; index >= 0; index--)
			strokes.Add(new KeyStroke(missingKeys[index], Up: true));

		return strokes.AsReadOnly();
	}
}
