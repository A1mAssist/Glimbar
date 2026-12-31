using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Glimbar.Core.Updates;

namespace Glimbar.Services.Updates;

internal static class ReleaseNotes
{
	private const string Prefix = "Glimbar.ReleaseNotes.";
	private static readonly Assembly App = typeof(ReleaseNotes).Assembly;
	internal static readonly string Version = App.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
		.InformationalVersion.Split('+')[0] ?? App.GetName().Version!.ToString(3);

	internal static bool ShouldShow(string installed, string? seen, bool welcomed) =>
		seen is null ? welcomed : UpdateSourceRules.CompareVersions(installed, seen) > 0;

	internal static bool NeedsBaseline(string? seen, bool welcomed) =>
		seen is null ? !welcomed : UpdateSourceRules.CompareVersions(Version, seen) is null;

	internal static string[] History(string installed)
	{
		var versions = App.GetManifestResourceNames()
			.Where(name => name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(".md", StringComparison.Ordinal))
			.Select(name => name[Prefix.Length..^3])
			.Where(version => UpdateSourceRules.CompareVersions(version, installed) <= 0).ToArray();
		Array.Sort(versions, (a, b) => UpdateSourceRules.CompareVersions(b, a) ?? 0);
		return versions;
	}

	internal static string[] Read(string version, bool chinese)
	{
		using var stream = App.GetManifestResourceStream(Prefix + version + ".md");
		if (stream == null) return [];
		using var reader = new StreamReader(stream);
		var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		// Bilingual releases put Chinese first. Earlier releases only have English notes.
		int split = Array.IndexOf(lines, "---");
		if (split >= 0) lines = chinese ? lines[..split] : lines[(split + 1)..];
		return lines.Where(line => !line.StartsWith("# ", StringComparison.Ordinal))
			.TakeWhile(line => line is not ("## 安装与升级" or "## Install or update" or "## Download and install"))
			.Select(line => Regex.Replace(line.Replace("`", ""), @"\[([^\]]+)\]\([^)]+\)", "$1"))
			.ToArray();
	}
}
