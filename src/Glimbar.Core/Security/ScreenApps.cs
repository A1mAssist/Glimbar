namespace Glimbar.Core.Security;

public readonly record struct ScreenApps(
	string? ProcessName,
	bool ActiveHere,
	bool ActiveIsGame,
	string? OtherProcessName);
