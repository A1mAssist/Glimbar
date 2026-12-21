using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AppRuleSetTests
{
	[Fact]
	public void MostSpecificRuleWinsAcrossPathPublisherClassAndDisplay()
	{
		var rules = new AppRuleSet(
		[
			new AppRuleCriteria("notepad", RuleBehaviour.Normal),
			new AppRuleCriteria(null, RuleBehaviour.Slim, ExecutablePath: @"C:\Apps\Tools\Foobar.exe"),
			new AppRuleCriteria("notepad", RuleBehaviour.Game, MonitorId: @"\\.\DISPLAY1"),
			new AppRuleCriteria(null, RuleBehaviour.Hide, Publisher: "Contoso", WindowClass: "Notepad", MonitorId: "DISPLAY2"),
		]);
		var target = new AppRuleTarget("Notepad", @"C:\Apps\Notepad\Notepad.exe", "Contoso Corporation", "Notepad", @"\\.\DISPLAY2");
		Assert.Equal(RuleBehaviour.Hide, rules.Lookup(target));
		Assert.Equal(RuleBehaviour.Game, rules.Lookup(target with { MonitorId = "DISPLAY1" }));
		Assert.Equal(RuleBehaviour.Normal, rules.Lookup(target with { Publisher = "Other", WindowClass = "Other", MonitorId = "DISPLAY3" }));
		Assert.Equal(RuleBehaviour.Slim, rules.Lookup(new AppRuleTarget("Foobar", @"C:\Apps\Tools\Foobar.exe")));
	}

	[Fact]
	public void CriteriaMustAllMatchAndEmptyRulesAreIgnored()
	{
		var rules = new AppRuleSet(
		[
			new AppRuleCriteria("", RuleBehaviour.Hide),
			new AppRuleCriteria("notepad", RuleBehaviour.Slim, Publisher: "Contoso", WindowClass: "Notepad"),
		]);
		Assert.Equal(1, rules.GetRuleCount());
		Assert.Equal(RuleBehaviour.Slim,
			rules.Lookup(new AppRuleTarget("notepad", Publisher: "Contoso", WindowClass: "Notepad")));
		Assert.Null(rules.Lookup(new AppRuleTarget("notepad", Publisher: "Contoso", WindowClass: "Other")));
		Assert.Null(rules.Lookup(new AppRuleTarget("calc", Publisher: "Contoso", WindowClass: "Notepad")));
	}

	[Fact]
	public void ScreenLookupFallsBackToTheOccludingAppOnlyWhenActiveAppHasNoRule()
	{
		var rules = new AppRuleSet(
		[
			new AppRuleCriteria("game", RuleBehaviour.Hide),
			new AppRuleCriteria("browser", RuleBehaviour.Game),
		]);
		var game = new AppRuleTarget("game");
		var browser = new AppRuleTarget("browser");
		Assert.Equal(RuleBehaviour.Hide,
			rules.LookupForScreen(new ScreenApps("game", ActiveHere: true, ActiveIsGame: false, "browser"), game, browser));
		Assert.Equal(RuleBehaviour.Hide,
			rules.LookupForScreen(new ScreenApps("browser", ActiveHere: false, ActiveIsGame: false, "game"), browser, game));
		Assert.Null(rules.LookupForScreen(new ScreenApps("unknown", ActiveHere: true, ActiveIsGame: true, "game"), new AppRuleTarget("unknown"), game));
	}
}
