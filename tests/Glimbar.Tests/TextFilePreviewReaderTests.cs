using System.IO;
using Glimbar.Rendering;

namespace Glimbar.Tests;

public sealed class TextFilePreviewReaderTests
{
	[Fact]
	public void OnlyCompleteTurnsAppearAndTruncationClearsThePreviousHeader()
	{
		string path = Path.GetTempFileName();
		try
		{
			File.WriteAllText(path, "{\"type\":\"custom-title\",\"customTitle\":\"Draft\"}\n" +
				"{\"type\":\"user\",\"message\":{\"content\":\"first\"}}\n");
			var reader = new TextFilePreviewReader(path);
			Assert.Equal("Draft", TextFilePreviewReader.ReadSessionName(path));
			Assert.Equal("first", reader.ReadSummary().Prompt);
			File.AppendAllText(path, "{\"type\":\"user\",\"message\":{\"content\":\"second\"}}");
			Assert.Equal("first", reader.ReadSummary().Prompt);
			File.AppendAllText(path, "\n");
			var updated = reader.ReadSummary();
			Assert.Equal("second", updated.Prompt);
			Assert.Equal("first", updated.FirstPrompt);
			File.WriteAllText(path, "");
			var cleared = reader.ReadSummary();
			Assert.Empty(cleared.Title);
			Assert.Empty(cleared.FirstPrompt);
			Assert.Empty(cleared.Prompt);
		}
		finally
		{
			File.Delete(path);
		}
	}
}
