namespace Glimbar.Core.Clipboard;

public static class TransferRateFormatter
{
	public static string FormatRate(double bytesPerSecond, bool useBits)
	{
		if (!useBits)
		{
			if (!(bytesPerSecond >= 1048576.0))
			{
				if (bytesPerSecond >= 1024.0)
				{
					return $"{bytesPerSecond / 1024.0:0} KB/s";
				}
				return $"{bytesPerSecond:0} B/s";
			}
			return $"{bytesPerSecond / 1048576.0:0.0} MB/s";
		}
		double bitsPerSecond = bytesPerSecond * 8.0;
		if (!(bitsPerSecond >= 1000000.0))
		{
			if (bitsPerSecond >= 1000.0)
			{
				return $"{bitsPerSecond / 1000.0:0} Kbps";
			}
			return $"{bitsPerSecond:0} bps";
		}
		return $"{bitsPerSecond / 1000000.0:0.0} Mbps";
	}
}
