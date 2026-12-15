using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public interface IDeckSurfaceHost
{
	DeckWake? WakeOnLanInfo => null;

	string HostName { get; }

	string AccentColor { get; }

	IReadOnlyList<DeckAction> DeckActions { get; }

	DeckStatus GetDeckStatus();

	void ExecuteCommand(string actionId);

	void MoveMouseBy(int dx, int dy);

	void ClickMouseButton(string button);

	void PressMouseButton(string button);

	void ReleaseMouseButton(string button);

	void ScrollMouseWheel(int amount);

	void ScrollMouseHorizontal(int amount);

	void ZoomMouseWheel(int amount);

	string Theme { get; }

	void TypeText(string text);

	void PressKey(string key, int times);

	void SetOutputVolume(double level);

	void SeekPlayback(double positionFraction);

	byte[]? GetMediaArtwork();

	byte[]? GetAppIcon(string actionId);

	IReadOnlyList<DeckAppChoice> GetAvailableAppChoices();

	byte[]? GetChoiceIcon(string choiceId);

	void PinApp(string choiceId);

	void UnpinApp(string actionId);

	void SetPhoneBattery(int percent, bool charging, string phoneName);
}
