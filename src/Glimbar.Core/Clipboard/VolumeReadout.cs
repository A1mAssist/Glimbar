namespace Glimbar.Core.Clipboard;

public sealed record VolumeReadout
{
	public string DefaultId { get; set; }

	public VolumeReading Default { get; set; }

	public string? TargetId { get; set; }

	public VolumeReading Target { get; set; }

	public bool ShowsDefault { get; set; }

	public VolumeReadout(string defaultId, VolumeReading @default, string? targetId, VolumeReading target, bool showsDefault)
	{
		this.DefaultId = defaultId;
		this.Default = @default;
		this.TargetId = targetId;
		this.Target = target;
		this.ShowsDefault = showsDefault;
	}

	public static VolumeReadout FromDefaultOutput(string defaultId, VolumeReading reading)
	{
		return new VolumeReadout(defaultId, reading, null, reading, false);
	}

	public VolumeReading Shown
	{
		get
		{
			if (TargetId != null && !ShowsDefault)
			{
				return Target;
			}
			return Default;
		}
	}

	public (VolumeReadout Next, bool PopUp) SelectTargetOutput(string? targetId, VolumeReading reading)
	{
		if (targetId != null)
		{
			return (Next: this with { TargetId = targetId, Target = reading }, PopUp: false);
		}
		return (Next: this with
		{
			TargetId = null,
			Default = reading,
			Target = reading,
			ShowsDefault = false
		}, PopUp: false);
	}

	public (VolumeReadout Next, bool PopUp) OnDefaultVolumeChanged(VolumeReading reading)
	{
		return (Next: this with
		{
			Default = reading,
			Target = (TargetId == null) ? reading : Target,
			ShowsDefault = TargetId != null
		}, PopUp: true);
	}

	public (VolumeReadout Next, bool PopUp) ApplyTargetReading(VolumeReading reading, bool keepShowingDefault)
	{
		if (TargetId == null)
		{
			return (Next: this, PopUp: false);
		}
		if (reading.DiffersFrom(Target))
		{
			return (Next: this with { Target = reading, ShowsDefault = false }, PopUp: true);
		}
		if (!ShowsDefault || keepShowingDefault)
		{
			return (Next: this, PopUp: false);
		}
		return (Next: this with { ShowsDefault = false }, PopUp: false);
	}

	public (VolumeReadout Next, bool PopUp) OnTargetVolumeSet(VolumeReading reading)
	{
		if (TargetId != null)
		{
			return (Next: this with { Target = reading, ShowsDefault = false }, PopUp: true);
		}
		return (Next: this, PopUp: false);
	}

	public VolumeReadout ResetForDefaultOutput(string defaultId, VolumeReading reading)
	{
		return FromDefaultOutput(defaultId, reading);
	}

	public void Deconstruct(
		out string defaultId,
		out VolumeReading defaultVolume,
		out string? targetId,
		out VolumeReading target,
		out bool showsDefault)
	{
		defaultId = DefaultId;
		defaultVolume = Default;
		targetId = TargetId;
		target = Target;
		showsDefault = ShowsDefault;
	}
}
