using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Clipboard;

public static class InterfaceRateSampler
{
	public const double MaxSampleWindowSeconds = 5.0;

	private const uint _loopbackInterfaceType = 24u;

	private const uint _tunnelInterfaceType = 131u;

	public static IReadOnlyList<InterfaceCounters> SelectActiveInterfaces(IReadOnlyList<InterfaceCounters> interfaces)
	{
		List<InterfaceCounters> hardwareInterfaces = interfaces.Where((InterfaceCounters interfaceCounter) => interfaceCounter.IsUp && interfaceCounter.IsHardware && !interfaceCounter.IsFilter).ToList();
		if (hardwareInterfaces.Count > 0)
		{
			return hardwareInterfaces;
		}
		return interfaces.Where(counter => counter.IsUp && !counter.IsFilter
			&& counter.Type is not (_loopbackInterfaceType or _tunnelInterfaceType)).ToList();
	}

	public static (double Down, double Up) CalculateBytesPerSecond(IReadOnlyList<InterfaceCounters> previousCounters, IReadOnlyList<InterfaceCounters> currentCounters, double elapsedSeconds)
	{
		if (!(elapsedSeconds > 0.0) || elapsedSeconds > MaxSampleWindowSeconds)
		{
			return (Down: 0.0, Up: 0.0);
		}
		ulong receivedBytes = 0uL;
		ulong sentBytes = 0uL;
		for (int i = 0; i < currentCounters.Count; i++)
		{
			var current = currentCounters[i];
			for (int j = 0; j < previousCounters.Count; j++)
			{
				var previous = previousCounters[j];
				if (previous.Luid == current.Luid)
				{
					if (current.Received >= previous.Received)
					{
						receivedBytes += current.Received - previous.Received;
					}
					if (current.Sent >= previous.Sent)
					{
						sentBytes += current.Sent - previous.Sent;
					}
					break;
				}
			}
		}
		return (Down: (double)receivedBytes / elapsedSeconds, Up: (double)sentBytes / elapsedSeconds);
	}
}
