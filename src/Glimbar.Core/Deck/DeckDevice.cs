using System;
using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckDevice(string id, string Name, string TokenHash, DateTimeOffset AddedAt, DateTimeOffset? LastSeen = null)
{
	public string Id { get; set; } = id;

	public string Name { get; set; } = Name;

	public string TokenHash { get; set; } = TokenHash;

	public DateTimeOffset AddedAt { get; set; } = AddedAt;

	public DateTimeOffset? LastSeen { get; set; } = LastSeen;

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckDevice");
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
		builder.Append(", TokenHash = ");
		builder.Append((object?)TokenHash);
		builder.Append(", AddedAt = ");
		builder.Append(AddedAt.ToString());
		builder.Append(", LastSeen = ");
		builder.Append(LastSeen.ToString());
		return true;
	}
}
