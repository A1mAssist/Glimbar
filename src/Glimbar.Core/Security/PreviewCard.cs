namespace Glimbar.Core.Security;

public sealed record PreviewCard
{
	public PreviewRect Card { get; set; }

	public PreviewRect Header { get; set; }

	public PreviewRect Icon { get; set; }

	public PreviewRect Title { get; set; }

	public PreviewRect Close { get; set; }

	public PreviewRect PictureRoom { get; set; }

	public PreviewRect Picture { get; set; }

	public PreviewRect MediaToolbar { get; set; }

	public PreviewRect Previous { get; set; }

	public PreviewRect PlayPause { get; set; }

	public PreviewRect Next { get; set; }

	public PreviewCard(PreviewRect card, PreviewRect header, PreviewRect icon, PreviewRect title, PreviewRect close, PreviewRect pictureRoom, PreviewRect picture,
		PreviewRect mediaToolbar = default, PreviewRect previous = default, PreviewRect playPause = default, PreviewRect next = default)
	{
		this.Card = card;
		this.Header = header;
		this.Icon = icon;
		this.Title = title;
		this.Close = close;
		this.PictureRoom = pictureRoom;
		this.Picture = picture;
		this.MediaToolbar = mediaToolbar;
		this.Previous = previous;
		this.PlayPause = playPause;
		this.Next = next;
	}

	public void Deconstruct(
		out PreviewRect card,
		out PreviewRect header,
		out PreviewRect icon,
		out PreviewRect title,
		out PreviewRect close,
		out PreviewRect pictureRoom,
		out PreviewRect picture)
	{
		card = Card;
		header = Header;
		icon = Icon;
		title = Title;
		close = Close;
		pictureRoom = PictureRoom;
		picture = Picture;
	}
}
