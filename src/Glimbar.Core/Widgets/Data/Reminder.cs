using System;
using System.Text.Json.Serialization;

namespace Glimbar.Core.Widgets.Data;

public sealed record Reminder
{
	public string Id { get; set; }

	public string Text { get; set; }

	public DateTimeOffset Due { get; set; }

	public ReminderRepeat Repeat { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public TimeOnly? RepeatAtLocalTime { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public string? TimeZoneId { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public DateTimeOffset? SnoozedUntil { get; set; }

	[JsonIgnore]
	public DateTimeOffset EffectiveDue => SnoozedUntil is { } snooze && snooze < Due ? snooze : Due;

	internal static string NewId() => Guid.NewGuid().ToString("n")[..8];

	public static Reminder Create(string text, DateTimeOffset due, ReminderRepeat repeat = ReminderRepeat.None) =>
		new(NewId(), text.Trim(), due, repeat);

	public Reminder(string id, string text, DateTimeOffset due, ReminderRepeat repeat = ReminderRepeat.None)
	{
		Id = id;
		Text = text;
		Due = due;
		Repeat = repeat;
	}

	public void Deconstruct(out string reminderId, out string text, out DateTimeOffset due, out ReminderRepeat repeat)
	{
		reminderId = Id;
		text = Text;
		due = Due;
		repeat = Repeat;
	}
}
