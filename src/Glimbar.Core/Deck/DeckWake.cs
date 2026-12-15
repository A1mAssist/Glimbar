using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckWake(string Mac, string Broadcast)
{
	public string Mac { get; set; } = Mac;

	public string Broadcast { get; set; } = Broadcast;

	public static DeckWake? TryCreateFromNetworkAddress(byte[]? mac, IPAddress address, IPAddress? mask)
	{
		if (mac == null || mac.Length != 6 || mac.All((byte macByte) => macByte == 0) || mask == null)
		{
			return null;
		}
		if (address.AddressFamily != AddressFamily.InterNetwork || mask.AddressFamily != AddressFamily.InterNetwork)
		{
			return null;
		}
		byte[] addressBytes = address.GetAddressBytes();
		byte[] maskBytes = mask.GetAddressBytes();
		byte[] broadcastBytes = new byte[4];
		for (int octet = 0; octet < 4; octet++)
		{
			broadcastBytes[octet] = (byte)(addressBytes[octet] | ~maskBytes[octet]);
		}
		return new DeckWake(string.Join(':', mac.Select((byte macByte) => macByte.ToString("X2", CultureInfo.InvariantCulture))), new IPAddress(broadcastBytes).ToString());
	}

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckWake");
		stringBuilder.Append(" { ");
		if (PrintMembers(stringBuilder))
		{
			stringBuilder.Append(' ');
		}
		stringBuilder.Append('}');
		return stringBuilder.ToString();
	}

	private bool PrintMembers(StringBuilder builder)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		builder.Append("Mac = ");
		builder.Append((object?)Mac);
		builder.Append(", Broadcast = ");
		builder.Append((object?)Broadcast);
		return true;
	}
}
