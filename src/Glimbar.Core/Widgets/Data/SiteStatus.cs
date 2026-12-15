using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public sealed record SiteStatus
{
	public const int MaxChecks = 60;

	public Uri Site { get; set; }

	public IReadOnlyList<SiteCheck> Checks { get; set; }

	public SiteCheck? Last => Checks.Count > 0 ? Checks[^1] : null;

	public SiteStatus(Uri site, IReadOnlyList<SiteCheck> checks)
	{
		Site = site;
		Checks = checks;
	}

	public SiteStatus AddCheck(SiteCheck check) =>
		this with { Checks = Checks.TakeLast(MaxChecks - 1).Append(check).ToList().AsReadOnly() };

	public double? Uptime => Checks.Count == 0 ? null : 100.0 * Checks.Count(check => check.Up) / Checks.Count;

	public void Deconstruct(out Uri site, out IReadOnlyList<SiteCheck> checks)
	{
		site = Site;
		checks = Checks;
	}
}
