using Glimbar.App;

namespace Glimbar.Tests;

public sealed class StartupCommandLineTests
{
	[Theory]
	[InlineData("--console-input", 1, "ConsoleInput")]
	[InlineData("--nightlight-helper", 1, "NightLightHelper")]
	[InlineData("--write-dump", 5, "WriteDump")]
	[InlineData("--taskbar-guard", 2, "TaskbarGuard")]
	[InlineData("--wallpaper-check", 3, "WallpaperCheck")]
	[InlineData("--start-menu-check", 4, "StartMenuCheck")]
	[InlineData("--tile", 4, "Tile")]
	[InlineData("--untile", 2, "Untile")]
	[InlineData("--web", 2, "OpenWeb")]
	[InlineData("--shelf", 2, "OpenShelf")]
	[InlineData("--notify", 2, "Notify")]
	public void TryParseCommand_RecognizesCommandsAtTheirMinimumLength(
		string commandName,
		int argumentCount,
		string expectedKind)
	{
		string[] arguments = CreateArguments(commandName, argumentCount);

		bool recognized = StartupCommandLine.TryParseCommand(arguments, out StartupCommand command);

		Assert.True(recognized);
		Assert.Equal(expectedKind, command.Kind.ToString());
		Assert.Same(arguments, command.Arguments);
	}

	[Fact]
	public void TryParseCommand_RejectsEmptyAndUnknownArguments()
	{
		Assert.False(StartupCommandLine.TryParseCommand(Array.Empty<string>(), out _));
		Assert.False(StartupCommandLine.TryParseCommand(new[] { "--unknown" }, out _));
	}

	[Fact]
	public void TryParseCommand_DoesNotTreatArgumentsAfterRestartHandoffAsCommands()
	{
		string[] arguments = { "--restart-after", "123", "1", "--notify", "title" };

		Assert.False(StartupCommandLine.TryParseCommand(arguments, out StartupCommand command));
		Assert.Equal(default, command);
	}

	[Theory]
	[InlineData("--write-dump", 4)]
	[InlineData("--taskbar-guard", 1)]
	[InlineData("--wallpaper-check", 2)]
	[InlineData("--start-menu-check", 3)]
	[InlineData("--tile", 3)]
	[InlineData("--notify", 1)]
	public void TryParseCommand_RejectsArgumentsBelowMinimumLength(string commandName, int argumentCount)
	{
		Assert.False(StartupCommandLine.TryParseCommand(
			CreateArguments(commandName, argumentCount),
			out _));
	}

	[Theory]
	[InlineData("--untile", 1)]
	[InlineData("--untile", 3)]
	[InlineData("--web", 1)]
	[InlineData("--web", 3)]
	[InlineData("--shelf", 1)]
	[InlineData("--shelf", 3)]
	public void TryParseCommand_RequiresExactLengthForSingleArgumentCommands(
		string commandName,
		int argumentCount)
	{
		Assert.False(StartupCommandLine.TryParseCommand(
			CreateArguments(commandName, argumentCount),
			out _));
	}

	[Theory]
	[InlineData("--console-input", 2)]
	[InlineData("--nightlight-helper", 2)]
	[InlineData("--write-dump", 6)]
	[InlineData("--taskbar-guard", 3)]
	[InlineData("--wallpaper-check", 4)]
	[InlineData("--start-menu-check", 5)]
	[InlineData("--tile", 6)]
	[InlineData("--notify", 4)]
	public void TryParseCommand_AllowsAdditionalArgumentsForPrefixCommands(
		string commandName,
		int argumentCount)
	{
		Assert.True(StartupCommandLine.TryParseCommand(
			CreateArguments(commandName, argumentCount),
			out _));
	}

	[Theory]
	[InlineData("--CONSOLE-INPUT")]
	[InlineData("--NIGHTLIGHT-HELPER")]
	[InlineData("--WRITE-DUMP")]
	[InlineData("--TASKBAR-GUARD")]
	[InlineData("--WALLPAPER-CHECK")]
	[InlineData("--START-MENU-CHECK")]
	public void TryParseCommand_UsesOrdinalCaseForHelperCommands(string commandName)
	{
		Assert.False(StartupCommandLine.TryParseCommand(
			CreateArguments(commandName, 6),
			out _));
	}

	[Theory]
	[InlineData("--TILE", 4, "Tile")]
	[InlineData("--UNTILE", 2, "Untile")]
	[InlineData("--WEB", 2, "OpenWeb")]
	[InlineData("--SHELF", 2, "OpenShelf")]
	[InlineData("--NOTIFY", 2, "Notify")]
	public void TryParseCommand_IgnoresCaseForNotificationCommands(
		string commandName,
		int argumentCount,
		string expectedKind)
	{
		bool recognized = StartupCommandLine.TryParseCommand(
			CreateArguments(commandName, argumentCount),
			out StartupCommand command);

		Assert.True(recognized);
		Assert.Equal(expectedKind, command.Kind.ToString());
	}

	[Theory]
	[InlineData("--DEMO-calm", "calm")]
	[InlineData("--demo-", "")]
	public void GetDemoMode_ExtractsTheSuffixAfterAnOrdinalIgnoreCasePrefix(
		string firstArgument,
		string expectedMode)
	{
		Assert.Equal(expectedMode, StartupCommandLine.GetDemoMode(new[] { firstArgument }));
	}

	[Fact]
	public void GetDemoMode_OnlyExaminesTheFirstArgument()
	{
		Assert.Null(StartupCommandLine.GetDemoMode(new[] { "--settings", "--demo-calm" }));
		Assert.Null(StartupCommandLine.GetDemoMode(Array.Empty<string>()));
	}

	[Fact]
	public void HasSettingsArgument_MatchesAnExactArgumentIgnoringCase()
	{
		Assert.True(StartupCommandLine.HasSettingsArgument(new[] { "--SETTINGS" }));
		Assert.True(StartupCommandLine.HasSettingsArgument(new[] { "--demo-calm", "--settings" }));
		Assert.False(StartupCommandLine.HasSettingsArgument(new[] { "--settings=true" }));
		Assert.False(StartupCommandLine.HasSettingsArgument(Array.Empty<string>()));
	}

	private static string[] CreateArguments(string commandName, int argumentCount)
	{
		string[] arguments = Enumerable.Repeat("argument", argumentCount).ToArray();
		arguments[0] = commandName;
		return arguments;
	}
}
