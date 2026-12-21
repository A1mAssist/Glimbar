namespace Glimbar.Platform.Windows;

public record struct PowerSnapshot(bool HasBattery, int Percent, bool OnAc, bool IsCharging, int SecondsRemaining = -1, bool PercentKnown = true);
