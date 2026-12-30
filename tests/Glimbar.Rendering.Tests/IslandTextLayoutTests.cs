using System.Globalization;
using Glimbar.Rendering;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class IslandTextLayoutTests
{
	[Fact]
	public void WidthAnimationReusesExactFitsWithoutSplittingJoinedElements()
	{
		using var font = new SKFont();
		int reads = 0;
		var layout = new IslandTextLayout((_, text) => { reads++; return StringInfo.ParseCombiningCharacters(text).Length * 10; });
		const string text = "A🧑‍🔬e\u0301中B";
		string At(float width) => layout.EllipsizeText(text, font, width);
		Assert.Equal("", At(9));
		Assert.Equal("…", At(10));
		Assert.Equal("A🧑‍🔬…", At(30));
		Assert.Equal("A🧑‍🔬e\u0301…", At(40));
		int warm = reads;
		Assert.Equal(text, At(50));
		Assert.Equal("A🧑‍🔬…", At(39.99f));
		Assert.Equal("A🧑‍🔬e\u0301…", At(49.99f));
		Assert.Equal(warm, reads);
		layout.ClearCaches();
		Assert.Equal("A🧑‍🔬…", At(30));
		Assert.True(reads > warm);
		string prefix = new('x', 239);
		Assert.Equal(prefix + "…", layout.EllipsizeText(prefix + "🧑‍🔬", font, 5000));
	}
}
