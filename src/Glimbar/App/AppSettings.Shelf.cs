using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	public bool RememberPinnedShelfItems { get; set; }
	public IReadOnlyList<string> PinnedShelfPaths { get; set; } = [];

	private string[] NormalizeShelfPins() => !RememberPinnedShelfItems ? [] : (PinnedShelfPaths ?? [])
		.Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !path.Contains('\0'))
		.Distinct(StringComparer.OrdinalIgnoreCase).Take(ShelfService.Capacity).ToArray();
}
