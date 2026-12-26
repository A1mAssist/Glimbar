using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Protocol;

public record struct PairedDevice(string Id, string Name, bool Connected, BatteryDevice Kind, Guid Container, bool Switchable = false)
{
	public readonly string Key => Container == Guid.Empty ? Id : Container.ToString();
}
