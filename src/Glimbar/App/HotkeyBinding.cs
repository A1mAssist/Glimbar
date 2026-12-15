namespace Glimbar.App;

public sealed record HotkeyBinding
{
	public string Action { get; set; }

	public string Gesture { get; set; }

	public HotkeyBinding(string action, string gesture)
	{
		this.Action = action;
		this.Gesture = gesture;
	}

	public void Deconstruct(out string action, out string gesture)
	{
		action = Action;
		gesture = Gesture;
	}
}
