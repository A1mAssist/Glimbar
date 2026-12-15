namespace Glimbar.Core.Widgets.Data;

public sealed record TodoItem
{
	public string Id { get; set; }

	public string Text { get; set; }

	public bool Done { get; set; }

	public TodoItem(string id, string text, bool done = false)
	{
		Id = id;
		Text = text;
		Done = done;
	}

	public void Deconstruct(out string todoId, out string text, out bool done)
	{
		todoId = Id;
		text = Text;
		done = Done;
	}
}
