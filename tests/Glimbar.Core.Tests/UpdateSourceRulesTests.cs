using System;
using Glimbar.Core.Updates;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class UpdateSourceRulesTests
{
	[Theory]
	[InlineData(null, "auto")]
	[InlineData("", "auto")]
	[InlineData("  ", "auto")]
	[InlineData("auto", "auto")]
	[InlineData(" AUTO ", "auto")]
	[InlineData("github", "github")]
	[InlineData(" GitHub ", "github")]
	[InlineData("gitee", "gitee")]
	[InlineData("GITEE", "gitee")]
	[InlineData("gitlab", "auto")]
	[InlineData("1", "auto")]
	public void NormalizesUpdateSourceValues(string? value, string expected)
	{
		Assert.Equal(expected, UpdateSourceRules.Normalize(value));
		Assert.Equal(expected, UpdateSourceRules.Format(UpdateSourceRules.Parse(value)));
	}

	[Theory]
	[InlineData(UpdateSourceKind.Auto, "auto")]
	[InlineData(UpdateSourceKind.GitHub, "github")]
	[InlineData(UpdateSourceKind.Gitee, "gitee")]
	public void FormatsUpdateSourceKind(UpdateSourceKind kind, string expected) =>
		Assert.Equal(expected, UpdateSourceRules.Format(kind));

	[Theory]
	[InlineData("v1.0.7", "1.0.7")]
	[InlineData("1.2.3", "1.2.3")]
	[InlineData("V1.0.7.2", "1.0.7.2")]
	[InlineData("1.0.7+build.5", "1.0.7+build.5")]
	public void ParsesStableVersions(string tag, string expectedVersion)
	{
		Assert.True(UpdateSourceRules.TryParseStableVersion(tag, out string? version));
		Assert.Equal(expectedVersion, version);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("v1.0")]
	[InlineData("v1.0.7-beta.1")]
	[InlineData("v1.0.7-rc")]
	[InlineData("latest")]
	[InlineData("v01.0.7")]
	[InlineData("v1.0.7+")]
	[InlineData("v1.0.7.0.1")]
	public void RejectsPrereleaseAndInvalidTags(string? tag) =>
		Assert.False(UpdateSourceRules.TryParseStableVersion(tag, out _));

	[Theory]
	[InlineData("1.0.10", "1.0.9", 1)]
	[InlineData("1.1.0", "1.0.99", 1)]
	[InlineData("v1.0.7", "1.0.7", 0)]
	[InlineData("2.0.0", "10.0.0", -1)]
	[InlineData("1.0.7-beta.2", "1.0.7-beta.1", 1)]
	[InlineData("1.0.7-beta.10", "1.0.7-beta.2", 1)]
	[InlineData("1.0.7-beta", "1.0.7-alpha", 1)]
	[InlineData("1.0.7-beta", "1.0.7", -1)]
	[InlineData("1.0.7-alpha.1", "1.0.7-alpha.beta", -1)]
	[InlineData("1.0.7+build.2", "1.0.7+build.1", 0)]
	public void ComparesSemVerPrecedence(string left, string right, int expected) =>
		Assert.Equal(expected, UpdateSourceRules.CompareVersions(left, right));

	[Fact]
	public void InvalidVersionsDoNotCompare()
	{
		Assert.Null(UpdateSourceRules.CompareVersions("1.0", "1.0.0"));
		Assert.Null(UpdateSourceRules.CompareVersions("1.0.0", "not-a-version"));
	}

	[Theory]
	[InlineData("1.1.0", "1.0.7", UpdateSourceKind.Gitee)]
	[InlineData("1.0.7", "1.1.0", UpdateSourceKind.GitHub)]
	[InlineData("1.0.7", "1.0.7", UpdateSourceKind.Gitee)]
	[InlineData("v1.0.7", "1.0.7", UpdateSourceKind.Gitee)]
	[InlineData("1.0.8-rc.1", "1.0.7", UpdateSourceKind.Gitee)]
	[InlineData("1.0.8", "1.0.8-rc.1", UpdateSourceKind.Gitee)]
	[InlineData("1.0.7", "1.0.8-rc.1", UpdateSourceKind.GitHub)]
	[InlineData("1.0.7", null, UpdateSourceKind.Gitee)]
	[InlineData(null, "1.0.7", UpdateSourceKind.GitHub)]
	[InlineData("not-valid", "1.0.7", UpdateSourceKind.GitHub)]
	[InlineData("1.0.7", "not-valid", UpdateSourceKind.Gitee)]
	[InlineData(null, null, null)]
	[InlineData("bad", "worse", null)]
	public void AutoPrefersHigherVersionAndGiteeOnTie(string? giteeVersion, string? gitHubVersion, UpdateSourceKind? expected) =>
		Assert.Equal(expected, UpdateSourceRules.ChooseAutoWinner(giteeVersion, gitHubVersion));
}
