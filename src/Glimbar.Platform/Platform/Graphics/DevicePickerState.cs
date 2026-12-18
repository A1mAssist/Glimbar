using System;
using System.Collections.Generic;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Graphics;

public record struct DevicePickerState(DevicePickerKind Kind, IReadOnlyList<AudioOutput> Devices)
{
	public static readonly DevicePickerState Empty = new DevicePickerState(DevicePickerKind.None, Array.Empty<AudioOutput>());
}
