using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class StartMenuPinPathTests
{
	[Fact]
	public void EnvironmentVariablesInStartMenuLinksAreExpanded()
	{
		string expanded = StartMenuPinPath.Expand(@"%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\OpenSynapse.lnk",
			name => name.Equals("ALLUSERSPROFILE", StringComparison.OrdinalIgnoreCase) ? @"C:\ProgramData" : null);

		Assert.Equal(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\OpenSynapse.lnk", expanded);
	}

	[Fact]
	public void WellKnownFoldersExpandWhenTheProcessEnvironmentIsMissing()
	{
		string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
			"Microsoft", "Windows", "Start Menu", "Programs", "Word.lnk");

		Assert.Equal(expected, StartMenuPinPath.Expand(@"%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\Word.lnk", _ => null));
	}

	[Fact]
	public void UnknownVariablesAndOtherShellPathsAreLeftAlone()
	{
		Assert.Equal(@"%GLIMBAR_UNKNOWN%\app.lnk", StartMenuPinPath.Expand(@"%GLIMBAR_UNKNOWN%\app.lnk", _ => null));
		Assert.Equal(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
			StartMenuPinPath.Expand(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", _ => null));
		Assert.Equal("", StartMenuPinPath.Expand(null, _ => "x"));
	}
}
