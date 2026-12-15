using System.Runtime.CompilerServices;
using System.Text;

namespace Glimbar.Core.Deck;

public sealed record DeckAction(string id, string Label, string Group, string Icon, bool Confirm = false)
{
	public string Id { get; set; } = id;

	public string Label { get; set; } = Label;

	public string Group { get; set; } = Group;

	public string Icon { get; set; } = Icon;

	public bool Confirm { get; set; } = Confirm;

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("DeckAction");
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
		builder.Append(", Label = ");
		builder.Append((object?)Label);
		builder.Append(", Group = ");
		builder.Append((object?)Group);
		builder.Append(", Icon = ");
		builder.Append((object?)Icon);
		builder.Append(", Confirm = ");
		builder.Append(Confirm.ToString());
		return true;
	}
}
