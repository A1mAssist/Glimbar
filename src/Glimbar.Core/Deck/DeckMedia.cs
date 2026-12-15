using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckMedia(string Title, string Artist, bool Playing, double Position, double DurationSeconds, bool CanSeek, int ArtVersion)
{
	public string Title { get; set; } = Title;

	public string Artist { get; set; } = Artist;

	public bool Playing { get; set; } = Playing;

	public double Position { get; set; } = Position;

	public double DurationSeconds { get; set; } = DurationSeconds;

	public bool CanSeek { get; set; } = CanSeek;

	public int ArtVersion { get; set; } = ArtVersion;

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckMedia");
		stringBuilder.Append(" { ");
		if (PrintMembers(stringBuilder))
		{
			stringBuilder.Append(' ');
		}
		stringBuilder.Append('}');
		return stringBuilder.ToString();
	}

	private bool PrintMembers(StringBuilder builder)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		builder.Append("Title = ");
		builder.Append((object?)Title);
		builder.Append(", Artist = ");
		builder.Append((object?)Artist);
		builder.Append(", Playing = ");
		builder.Append(Playing.ToString());
		builder.Append(", Position = ");
		builder.Append(Position.ToString());
		builder.Append(", DurationSeconds = ");
		builder.Append(DurationSeconds.ToString());
		builder.Append(", CanSeek = ");
		builder.Append(CanSeek.ToString());
		builder.Append(", ArtVersion = ");
		builder.Append(ArtVersion.ToString());
		return true;
	}
}
