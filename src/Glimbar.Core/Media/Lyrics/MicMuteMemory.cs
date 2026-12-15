using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Media.Lyrics;

public sealed record MicMuteMemory
{
	public bool Muted { get; set; }

	public IReadOnlyList<string> Ids { get; set; }

	private static readonly StringComparer _deviceComparer = StringComparer.OrdinalIgnoreCase;

	public static readonly MicMuteMemory Empty = new MicMuteMemory(false, Array.Empty<string>());

	public MicMuteMemory(bool muted, IReadOnlyList<string> ids)
	{
		this.Muted = muted;
		this.Ids = ids;

	}

	public MicMutePlan PlanMute(bool muteRequested, string preferredDeviceId, IReadOnlyList<MicState> devices)
	{
		if (!muteRequested)
		{
			string[] toMute = (from device in devices
							   where !device.Muted && (!device.Software || _deviceComparer.Equals(device.Id, preferredDeviceId))
							   select device.Id).ToArray();
			List<string> rememberedIds = new List<string>();
			rememberedIds.AddRange(Ids.Union(toMute, _deviceComparer));
			return new MicMutePlan(new MicMuteMemory(true, rememberedIds.AsReadOnly()), toMute, Array.Empty<string>());
		}
		string[] toUnmute = (from device in devices
							 where device.Muted && (_deviceComparer.Equals(device.Id, preferredDeviceId) || Ids.Contains(device.Id, _deviceComparer))
							 select device.Id).ToArray();
		string[] disconnectedIds = (from id in Ids
									where !devices.Any((MicState mic) => _deviceComparer.Equals(mic.Id, id))
									select id).ToArray();
		return new MicMutePlan(new MicMuteMemory(false, disconnectedIds), Array.Empty<string>(), toUnmute);
	}

	public MicMutePlan PlanDeviceReconciliation(IReadOnlyList<MicState> devices)
	{
		if (!Muted)
		{
			string[] toRestore = (from device in devices
								  where device.Muted && Ids.Contains(device.Id, _deviceComparer)
								  select device.Id).ToArray();
			string[] disconnectedIds = (from id in Ids
										where !devices.Any((MicState mic) => _deviceComparer.Equals(mic.Id, id))
										select id).ToArray();
			return new MicMutePlan((disconnectedIds.Length == Ids.Count) ? this : new MicMuteMemory(false, disconnectedIds), Array.Empty<string>(), toRestore);
		}
		string[] toMute = (from device in devices
						   where !device.Muted && !device.Software && !Ids.Contains(device.Id, _deviceComparer)
						   select device.Id).ToArray();
		string[] releasedIds = (from device in devices
								where !device.Muted && Ids.Contains(device.Id, _deviceComparer)
								select device.Id).ToArray();
		if (toMute.Length == 0 && releasedIds.Length == 0)
		{
			return new MicMutePlan(this, Array.Empty<string>(), Array.Empty<string>());
		}
		List<string> rememberedIds = new List<string>();
		rememberedIds.AddRange(Ids.Except(releasedIds, _deviceComparer).Union(toMute, _deviceComparer));
		return new MicMutePlan(new MicMuteMemory(true, rememberedIds.AsReadOnly()), toMute, Array.Empty<string>());
	}

	public MicMuteMemory ReleaseDevice(string deviceId, bool force)
	{
		if (!Muted || force || !Ids.Contains(deviceId, _deviceComparer))
		{
			return this;
		}
		return new MicMuteMemory(false, Ids);
	}

	public void Deconstruct(out bool muted, out IReadOnlyList<string> ids)
	{
		muted = Muted;
		ids = Ids;
	}
}
