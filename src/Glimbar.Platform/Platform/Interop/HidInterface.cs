namespace Glimbar.Platform.Interop;

internal record struct HidInterface(string Path, ushort UsagePage, ushort Usage, int FeatureLength, string Product, int InputLength = 0);
