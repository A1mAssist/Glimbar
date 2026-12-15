using Glimbar.Recovery;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class RecoveryDataTests
{
	[Fact]
	public void Read_Int32_RoundTrips()
	{
		int value = RawData.Read<int>(new byte[] { 42, 0, 0, 0 });

		Assert.Equal(42, value);
	}

	[Fact]
	public void Read_RejectsWrongSize()
	{
		Assert.Throws<ArgumentException>(() => RawData.Read<int>(new byte[3]));
	}

	[Fact]
	public void PhoneFilePage_IncludesStylesAndScriptAlongsideEncodedContent()
	{
		string page = PhoneFilePageRenderer.RenderPage(
			[new PhoneFile("F & B.txt", 42, false)],
			extras: new PhonePageExtras("Desk <1>", "#123456"));

		Assert.Contains(":root{--accent:#123456", page);
		Assert.Contains(":root{--ink:", page);
		Assert.Contains("Desk &lt;1&gt;", page);
		Assert.Contains("F &amp; B.txt", page);
		Assert.Contains("<script>(function(){", page);
		Assert.EndsWith("</script></body></html>", page);
	}

	[Fact]
	public void EmbeddedFont_CanBeLoadedFromTheCoreAssembly()
	{
		var font = RawData.LoadEmbedded(typeof(RawData).Assembly, "Glimbar.Core.Fonts.geist-latin.woff2");
		Assert.True(font.AsSpan().StartsWith("wOF2"u8));
	}

	[Fact]
	public void MissingEmbeddedResource_Throws()
	{
		Assert.Throws<InvalidOperationException>(() =>
			RawData.LoadEmbedded(typeof(RawData).Assembly, "Glimbar.Missing.bin"));
	}
}
