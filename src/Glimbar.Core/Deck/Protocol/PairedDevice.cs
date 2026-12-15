using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public record struct PairedDevice(string Id, string Name, bool Connected, BatteryDevice Kind, Guid Container, bool Switchable = false);
