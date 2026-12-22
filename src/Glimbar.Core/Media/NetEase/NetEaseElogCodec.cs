namespace Glimbar.Core.Media.NetEase;

public static class NetEaseElogCodec
{
	public static byte Decode(byte value)
	{
		int high = value >> 4;
		int low = value & 15;
		return (byte)(((high ^ ((low + 8) & 15)) << 4) | ((value >> 6) << 2) | ((~high) & 3));
	}
}
