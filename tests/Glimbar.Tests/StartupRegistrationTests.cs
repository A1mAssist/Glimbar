using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class StartupRegistrationTests
{
	[Theory]
	[InlineData(false, true, false, true)]
	[InlineData(true, true, true, true)]
	[InlineData(false, true, true, false)]
	[InlineData(true, false, false, false)]
	[InlineData(false, false, false, false)]
	public void BothAcceptanceAndReadbackAreRequired(bool requested, bool accepted, bool actual, bool success)
	{
		bool? attempted = null;
		var result = StartupRegistration.ApplyStartupState(requested, enabled =>
		{
			attempted = enabled;
			return accepted;
		}, () =>
		{
			Assert.Equal(requested, attempted);
			return actual;
		});
		Assert.Equal(new StartupChangeResult(success, actual), result);
	}

	[Theory]
	[InlineData(true, true)]
	[InlineData(false, null)]
	public void ExceptionsNeverLookLikeASuccessfulDisable(bool writeFails, bool? expected)
	{
		var previous = AppLogger.Sink;
		try
		{
			AppLogger.Sink = _ => { };
			var result = StartupRegistration.ApplyStartupState(false,
				_ => writeFails ? throw new UnauthorizedAccessException() : true,
				() => writeFails ? true : throw new InvalidOperationException());
			Assert.Equal(new StartupChangeResult(false, expected), result);
		}
		finally { AppLogger.Sink = previous; }
	}
}
