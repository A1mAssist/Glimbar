using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Glimbar.Core.Store;

namespace Glimbar.Tests;

public sealed class CoreSecurityRulesTests
{
	private sealed class ShortReadStream(byte[] bytes) : MemoryStream(bytes)
	{
		public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(2, count));
	}

	[Fact]
	public void BlockMapCoalescesShortReadsAndRejectsTruncatedFiles()
	{
		const string xml = """
			<BlockMap xmlns="http://schemas.microsoft.com/appx/2010/blockmap" HashMethod="http://www.w3.org/2001/04/xmlenc#sha256">
			  <File Name="sample" Size="3"><Block Hash="ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0="/></File>
			  <File Name="blank" Size="0"/>
			</BlockMap>
			""";
		var files = BlockMapParser.Parse(xml);
		using var complete = new ShortReadStream("abc"u8.ToArray());
		using var truncated = new ShortReadStream("ab"u8.ToArray());
		using var blank = new MemoryStream();
		Assert.Equal(BlockMatch.Same, BlockMapParser.CompareStream(complete, files["SAMPLE"]));
		Assert.Equal(BlockMatch.Changed, BlockMapParser.CompareStream(truncated, files["sample"]));
		Assert.Equal(BlockMatch.Same, BlockMapParser.CompareStream(blank, files["blank"]));
		Assert.Null(BlockMapParser.TryParse("<BlockMap/>"));
	}

	[Fact]
	public void PackageSignatureRequiresContentAfterHeaderAndACompleteBlockDigest()
	{
		Assert.False(CertificateChainValidator.HasMagicHeader("PKCX"u8));
		Assert.True(CertificateChainValidator.StripMagicHeader("PKCXdata"u8).SequenceEqual("data"u8));
		Assert.True(CertificateChainValidator.StripMagicHeader("bad header"u8).IsEmpty);
		byte[] block = [.. "AXBM"u8, .. Convert.FromBase64String("ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=")];
		Assert.True(CertificateChainValidator.VerifyTrustBlock(block, "abc"u8));
		Assert.False(CertificateChainValidator.VerifyTrustBlock(block, "abd"u8));
		Assert.Null(CertificateChainValidator.ExtractTrustBlockHash(block.AsSpan(0, block.Length - 1)));
	}

	[Theory]
	[InlineData("EB9204785126C26ADADCBBD44FE2B0C642A71078")]
	[InlineData("8F43288AD272F3103B6FB1428485EA3014C0BCFE")]
	[InlineData("3B1EFD3A66EA28B16697394703A72CA340A05BD5")]
	public void ThumbprintsRequireAnExactCaseInsensitiveMatch(string fingerprint)
	{
		Assert.True(CertificateChainValidator.IsTrustedThumbprint(fingerprint.ToLowerInvariant()));
		Assert.False(CertificateChainValidator.IsTrustedThumbprint(" " + fingerprint));
		Assert.False(CertificateChainValidator.IsTrustedThumbprint(fingerprint[..^1]));
		Assert.False(CertificateChainValidator.IsTrustedThumbprint(""));
	}

	[Fact]
	public void IssuerRequiresMatchingNameBasicConstraintsAndSignatureBeforeCheckingTrust()
	{
		var method = typeof(CertificateChainValidator).GetMethod("FindIssuer", BindingFlags.NonPublic | BindingFlags.Static);
		Assert.NotNull(method);
		var findIssuer = method.CreateDelegate<Func<X509Certificate2, X509Certificate2Collection, X509Certificate2?>>();
		using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
		using var leaf = Certificate(key, "CN=Test", false);
		using var otherName = Certificate(key, "CN=Other", true);
		using var missingConstraints = Certificate(key, "CN=Test", null);
		using var wrongSigner = Certificate(otherKey, "CN=Test", true);
		using var issuer = Certificate(key, "CN=Test", true);
		using var second = Certificate(key, "CN=Test", true);
		var chain = new X509Certificate2Collection { otherName, missingConstraints, leaf, wrongSigner };
		Assert.Null(findIssuer(leaf, chain));
		Assert.False(CertificateChainValidator.IsChainTrusted(leaf, chain));
		chain.Add(issuer);
		chain.Add(second);
		Assert.Same(issuer, findIssuer(leaf, chain));
		Assert.False(CertificateChainValidator.IsChainTrusted(leaf, chain));
	}

	private static X509Certificate2 Certificate(ECDsa key, string subject, bool? authority)
	{
		var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
		if (authority is bool isCa)
			request.CertificateExtensions.Add(new X509BasicConstraintsExtension(isCa, false, 0, true));
		var now = DateTimeOffset.UtcNow;
		return request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(5));
	}

	[Theory]
	[InlineData("Control+Alt+Shift+Windows+A", 15u, 65u)]
	[InlineData("  f24 + meta ++ WIN + ctrl + Control ", 10u, 135u)]
	[InlineData("Shift+0xFE", 4u, 254u)]
	[InlineData("Win+Return", 8u, 13u)]
	public void HotkeysAllowModifierAliasesAndOneKeyInAnyOrder(string text, uint modifiers, uint key)
	{
		Assert.True(HotkeyGesture.TryParse(text, out var gesture));
		Assert.Equal(new HotkeyGesture(modifiers, key), gesture);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("+ +")]
	[InlineData("Ctrl+Alt")]
	[InlineData("F1")]
	[InlineData("Win+A+B")]
	[InlineData("Ctrl+F25")]
	[InlineData("Meta+0xFF")]
	public void RejectedHotkeysLeaveNoPartialGesture(string? text)
	{
		Assert.False(HotkeyGesture.TryParse(text, out var gesture));
		Assert.Equal(default, gesture);
	}

	private static readonly PlacementFacts Fullscreen = new(Cover.Fullscreen, null, ForegroundIsGame: false,
		ExclusiveFullscreen: false, GamerOverlay: true, StripShowsAnything: true, StripEverywhere: false,
		HideInFullscreen: true, Reminding: false, HiddenByUser: false, ForegroundIsFullscreen: true);

	[Theory]
	[InlineData(null, true, false, false, false)]
	[InlineData(RuleBehaviour.Normal, false, false, false, false)]
	[InlineData(RuleBehaviour.Slim, false, true, true, false)]
	[InlineData(RuleBehaviour.Hide, false, false, true, true)]
	[InlineData(RuleBehaviour.Game, false, false, true, true)]
	public void ExplicitRulesControlFullscreenPlacement(RuleBehaviour? rule, bool overlay, bool slim, bool covered, bool hide)
	{
		var facts = Fullscreen with { Rule = rule, StripOverFullscreen = true };
		Assert.Equal(new Placement(overlay, slim, covered, hide), PlacementResolver.Resolve(facts));
	}

	[Fact]
	public void RemindersKeepFullscreenGamesHiddenButCanRevealOtherApps()
	{
		var game = Fullscreen with { ForegroundIsGame = true, HiddenByUser = true };
		Assert.Equal(new Placement(false, false, true, true), PlacementResolver.Resolve(game with { Reminding = true }));
		Assert.Equal(new Placement(false, false, true, false), PlacementResolver.Resolve(Fullscreen with { Reminding = true }));
		Assert.Equal(new Placement(false, false, true, true), PlacementResolver.Resolve(Fullscreen));
	}

	[Theory]
	[InlineData(false, false, false)]
	[InlineData(false, true, false)]
	[InlineData(true, true, false)]
	[InlineData(false, true, true)]
	public void FullscreenGamesHideWithoutEnablingTheHideAllSwitch(bool exclusive, bool overlay, bool reminding)
	{
		var game = Fullscreen with
		{
			ForegroundIsGame = true,
			ExclusiveFullscreen = exclusive,
			GamerOverlay = overlay,
			StripEverywhere = true,
			StripOverFullscreen = true,
			HideInFullscreen = false,
			Reminding = reminding
		};
		Assert.Equal(new Placement(false, false, true, true), PlacementResolver.Resolve(game));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NonGameFullscreenAppsKeepTheirSlimStripByDefault(bool exclusive)
	{
		var app = Fullscreen with { ExclusiveFullscreen = exclusive, GamerOverlay = false, HideInFullscreen = false };
		Assert.Equal(new Placement(false, false, true, false), PlacementResolver.Resolve(app));
	}

	[Theory]
	[InlineData(Cover.None, false, false)]
	[InlineData(Cover.Covered, false, true)]
	[InlineData(Cover.None, true, false)]
	[InlineData(Cover.Covered, true, true)]
	public void WindowedGamesRetainTheirOverlayAndCoverageSettings(Cover cover, bool overlay, bool covered)
	{
		var game = Fullscreen with { Cover = cover, ForegroundIsGame = true, ForegroundIsFullscreen = false, GamerOverlay = overlay };
		Assert.Equal(new Placement(overlay, false, covered, false), PlacementResolver.Resolve(game));
	}

	[Fact]
	public void FullscreenWindowBehindAWindowedGameDoesNotTriggerAutomaticHiding()
	{
		var game = Fullscreen with
		{
			ForegroundIsGame = true,
			ForegroundIsFullscreen = false,
			GamerOverlay = false,
			HideInFullscreen = false
		};
		Assert.Equal(new Placement(false, false, true, false), PlacementResolver.Resolve(game));
	}

	[Fact]
	public void SwitchingAwayFromAFullscreenGameRestoresTheCoveredIsland()
	{
		var game = Fullscreen with { ForegroundIsGame = true, HideInFullscreen = false };
		Assert.True(PlacementResolver.Resolve(game).Hide);
		var app = game with { ForegroundIsGame = false, ForegroundIsFullscreen = false, Cover = Cover.Covered };
		Assert.Equal(new Placement(false, false, true, false), PlacementResolver.Resolve(app));
	}

	[Fact]
	public void GameOnAnotherMonitorDoesNotHideThisMonitorsIsland()
	{
		var otherScreen = Fullscreen with
		{
			Cover = Cover.None,
			ForegroundIsGame = false,
			ForegroundIsFullscreen = false,
			HideInFullscreen = false
		};
		Assert.Equal(new Placement(false, false, false, false), PlacementResolver.Resolve(otherScreen));
	}

	[Theory]
	[InlineData(RuleBehaviour.Normal, false, false)]
	[InlineData(RuleBehaviour.Slim, true, true)]
	public void ExplicitVisibleRulesOverrideAutomaticGameHiding(RuleBehaviour rule, bool slim, bool covered)
	{
		var game = Fullscreen with { Rule = rule, ForegroundIsGame = true };
		Assert.Equal(new Placement(false, slim, covered, false), PlacementResolver.Resolve(game));
	}
}
