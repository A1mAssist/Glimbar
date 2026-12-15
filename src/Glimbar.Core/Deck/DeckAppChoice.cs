using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckAppChoice(string id, string Name)
{
	public string Id { get; set; } = id;

	public string Name { get; set; } = Name;

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckAppChoice");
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
		builder.Append("Id = ");
		builder.Append((object?)Id);
		builder.Append(", Name = ");
		builder.Append((object?)Name);
		return true;
	}
}
