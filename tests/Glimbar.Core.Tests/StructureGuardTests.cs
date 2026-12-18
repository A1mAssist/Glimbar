using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class StructureGuardTests
{
	private static readonly string[] LegacyClasses = ["IslandWindowHost", "IslandController", "IslandRenderer"];

	[Fact]
	public void LegacyClassesCannotGainNewPartialFiles()
	{
		string root = FindRepositoryRoot();
		ArchitectureBaseline baseline = LoadBaseline(root);
		foreach (string className in LegacyClasses)
		{
			string[] actual = LegacyFiles(root, className).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray();
			string[] allowed = baseline.PartialFiles[className].Order(StringComparer.Ordinal).ToArray();
			string[] added = actual.Except(allowed, StringComparer.Ordinal).ToArray();
			string[] stale = allowed.Except(actual, StringComparer.Ordinal).ToArray();
			Assert.True(added.Length == 0, $"{className} gained forbidden partial files: {string.Join(", ", added)}");
			Assert.True(stale.Length == 0, $"{className} baseline is stale; remove: {string.Join(", ", stale)}");
		}
	}

	[Fact]
	public void LegacyClassesCannotGrowFieldsMethodsOrLines()
	{
		string root = FindRepositoryRoot();
		ArchitectureBaseline baseline = LoadBaseline(root);
		foreach (string className in LegacyClasses)
		{
			ClassMetrics metrics = Measure(LegacyFiles(root, className));
			MetricsLimit limit = baseline.Metrics[className];
			Assert.True(metrics.Fields <= limit.Fields, $"{className} fields {metrics.Fields} > {limit.Fields}");
			Assert.True(metrics.Methods <= limit.Methods, $"{className} methods {metrics.Methods} > {limit.Methods}");
			Assert.True(metrics.NonEmptyLines <= limit.NonEmptyLines, $"{className} non-empty lines {metrics.NonEmptyLines} > {limit.NonEmptyLines}");
		}
	}

	[Fact]
	public void CoreProjectHasNoApplicationOrPlatformDependencies()
	{
		string root = FindRepositoryRoot();
		string project = File.ReadAllText(Path.Combine(root, "src", "Glimbar.Core", "Glimbar.Core.csproj"));
		Assert.DoesNotContain("<ProjectReference", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("<UseWPF>true", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("<UseWindowsForms>true", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("SkiaSharp", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("Vortice", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("PackageReference", project, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void PlatformProjectOnlyReferencesCoreAndHasNoUiFrameworkDependency()
	{
		string root = FindRepositoryRoot();
		string project = File.ReadAllText(Path.Combine(root, "src", "Glimbar.Platform", "Glimbar.Platform.csproj"));
		string references = string.Join(" ", Regex.Matches(project, @"<ProjectReference\s+Include=""([^""]+)""")
			.Select(match => Path.GetFileNameWithoutExtension(match.Groups[1].Value.Replace('\\', '/'))));
		Assert.Equal("Glimbar.Core", references);
		Assert.DoesNotContain("<UseWPF>true", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("<UseWindowsForms>true", project, StringComparison.OrdinalIgnoreCase);
		Assert.DoesNotContain("ManagedShell", project, StringComparison.OrdinalIgnoreCase);
		foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Glimbar.Platform"), "*.cs", SearchOption.AllDirectories))
		{
			string source = File.ReadAllText(file);
			Assert.DoesNotContain("System.Windows.Interop", source, StringComparison.Ordinal);
			Assert.DoesNotContain("System.Windows.Threading", source, StringComparison.Ordinal);
			Assert.DoesNotContain("System.Windows.Controls", source, StringComparison.Ordinal);
			Assert.DoesNotContain("System.Windows.Automation", source, StringComparison.Ordinal);
			Assert.DoesNotContain("using Glimbar.App", source, StringComparison.Ordinal);
		}
	}

	private static List<string> LegacyFiles(string root, string className)
	{
		return Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
			.Where(path =>
			{
				string name = Path.GetFileName(path);
				return name == className + ".cs" || name.StartsWith(className + ".", StringComparison.Ordinal);
			})
			.ToList();
	}

	private static ClassMetrics Measure(IEnumerable<string> files)
	{
		int fields = 0, methods = 0, nonEmptyLines = 0;
		foreach (string file in files)
		{
			foreach (string line in File.ReadLines(file))
			{
				string trimmed = line.Trim();
				if (trimmed.Length > 0)
				{
					nonEmptyLines++;
				}
				if (!line.StartsWith('\t') || line.StartsWith("\t\t", StringComparison.Ordinal) || !Regex.IsMatch(trimmed, @"^(private|protected|internal|public)\s"))
				{
					continue;
				}
				if (Regex.IsMatch(trimmed, @"^(private|protected|internal|public)\s+(static\s+|sealed\s+|partial\s+|abstract\s+|unsafe\s+|new\s+)*(class|record|struct|enum|interface)\b"))
				{
					continue;
				}
				if (Regex.IsMatch(trimmed, @"\bevent\b"))
				{
					continue;
				}
				int paren = trimmed.IndexOf('(');
				int equals = trimmed.IndexOf('=');
				int brace = trimmed.IndexOf('{');
				if (paren >= 0 && (equals < 0 || paren < equals) && (brace < 0 || paren < brace))
				{
					methods++;
					continue;
				}
				if (trimmed.Contains('{') || (trimmed.Contains("=>") && (paren < 0 || trimmed.IndexOf("=>", StringComparison.Ordinal) < paren)))
				{
					continue;
				}
				if (equals >= 0 || trimmed.EndsWith(';') || trimmed.EndsWith(','))
				{
					fields++;
				}
			}
		}
		return new ClassMetrics(fields, methods, nonEmptyLines);
	}

	private static ArchitectureBaseline LoadBaseline(string root)
	{
		string path = Path.Combine(root, "tests", "Glimbar.Core.Tests", "Architecture", "architecture-baseline.json");
		JsonSerializerOptions options = new()
		{
			PropertyNameCaseInsensitive = true
		};
		return JsonSerializer.Deserialize<ArchitectureBaseline>(File.ReadAllText(path), options)
			?? throw new InvalidOperationException("Architecture baseline is empty.");
	}

	private static string FindRepositoryRoot()
	{
		DirectoryInfo? directory = new(AppContext.BaseDirectory);
		while (directory is not null)
		{
			if (File.Exists(Path.Combine(directory.FullName, "Glimbar.sln")))
			{
				return directory.FullName;
			}
			directory = directory.Parent;
		}
		throw new InvalidOperationException("Could not find Glimbar.sln.");
	}

	private sealed record ClassMetrics(int Fields, int Methods, int NonEmptyLines);

	private sealed record MetricsLimit(int Fields, int Methods, int NonEmptyLines);

	private sealed record ArchitectureBaseline(Dictionary<string, string[]> PartialFiles, Dictionary<string, MetricsLimit> Metrics);
}
