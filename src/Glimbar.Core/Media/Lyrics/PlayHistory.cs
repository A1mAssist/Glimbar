using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public sealed record PlayHistory
{
	public static readonly TimeSpan ResumeWindow = TimeSpan.FromSeconds(90);
	public static readonly PlayHistory Empty = new();

	public string Last { get; private set; } = "";
	public string Anchor { get; private set; } = "";
	private TimeSpan ElapsedBeforeResume { get; set; }
	private DateTime? PlayingSince { get; set; }

	public PlayHistory Update(IReadOnlyList<SessionFacts> sessions, string preferredAppId, DateTime now)
	{
		string playing = SelectAppId(sessions, preferredAppId);
		if (playing.Length == 0)
			return PlayingSince is null ? this : this with { ElapsedBeforeResume = GetElapsed(now), PlayingSince = null };
		if (playing == Last)
			return PlayingSince is null ? this with { PlayingSince = now } : this;

		// A short interruption keeps the original resume target, even across multiple switches.
		string anchor = Anchor;
		if (playing != Anchor && Last.Length > 0 && (Anchor.Length == 0 || GetElapsed(now) >= ResumeWindow))
			anchor = Last;
		return new PlayHistory { Last = playing, Anchor = anchor, PlayingSince = now };
	}

	public string GetResumeAppId(DateTime now) =>
		Anchor.Length > 0 && Anchor != Last && GetElapsed(now) < ResumeWindow ? Anchor : "";

	private TimeSpan GetElapsed(DateTime now) =>
		ElapsedBeforeResume + (PlayingSince is DateTime start && now > start ? now - start : TimeSpan.Zero);

	private string SelectAppId(IReadOnlyList<SessionFacts> sessions, string preferredAppId)
	{
		string? first = null;
		string? preferred = null;
		foreach (SessionFacts session in sessions)
		{
			if (session.State != PlaybackState.Playing || session.Id.Length == 0)
				continue;
			if (session.Id == Last)
				return Last;
			if (session.Id == preferredAppId)
				preferred = session.Id;
			first ??= session.Id;
		}
		return preferred ?? first ?? "";
	}
}
