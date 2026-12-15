using System;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.UiSupport;

public sealed record Tile
{
	public string Id { get; set; }

	public string Title { get; set; }

	public string Value { get; set; }

	public string Detail { get; set; }

	public float? Progress { get; set; }

	public TileState State { get; set; }

	public DateTimeOffset UpdatedAt { get; set; }

	public DateTimeOffset ExpiresAt { get; set; }

	public Tile(string id, string title, string value, string detail, float? progress, TileState state, DateTimeOffset updatedAt, DateTimeOffset expiresAt)
	{
		this.Id = id;
		this.Title = title;
		this.Value = value;
		this.Detail = detail;
		this.Progress = progress;
		this.State = state;
		this.UpdatedAt = updatedAt;
		this.ExpiresAt = expiresAt;

	}

	public void Deconstruct(
		out string id,
		out string title,
		out string value,
		out string detail,
		out float? progress,
		out TileState state,
		out DateTimeOffset updatedAt,
		out DateTimeOffset expiresAt)
	{
		id = Id;
		title = Title;
		value = Value;
		detail = Detail;
		progress = Progress;
		state = State;
		updatedAt = UpdatedAt;
		expiresAt = ExpiresAt;
	}
}
