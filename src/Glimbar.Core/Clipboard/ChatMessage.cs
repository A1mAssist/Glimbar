using System;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public sealed record ChatMessage
{
	public ChatPlatform Platform { get; set; }

	public string Id { get; set; }

	public string Author { get; set; }

	public string Text { get; set; }

	public uint Color { get; set; }

	public DateTimeOffset At { get; set; }

	public string Amount { get; set; }

	public string Login { get; set; }

	public ChatMessage(ChatPlatform platform, string id, string author, string text, uint color, DateTimeOffset at, string amount = "", string login = "")
	{
		this.Platform = platform;
		this.Id = id;
		this.Author = author;
		this.Text = text;
		this.Color = color;
		this.At = at;
		this.Amount = amount;
		this.Login = login;

	}

	public void Deconstruct(
		out ChatPlatform platform,
		out string id,
		out string author,
		out string text,
		out uint color,
		out DateTimeOffset at,
		out string amount,
		out string login)
	{
		platform = Platform;
		id = Id;
		author = Author;
		text = Text;
		color = Color;
		at = At;
		amount = Amount;
		login = Login;
	}
}
